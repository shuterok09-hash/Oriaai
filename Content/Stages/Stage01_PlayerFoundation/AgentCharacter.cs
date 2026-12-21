using System;
using System.Collections.Generic;
using System.IO;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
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

    /// <summary>
    /// Core vanilla combat archetypes used for a lightweight weapon affinity.
    /// Adaptive keeps custom DamageClass implementations neutral.
    /// </summary>
    public enum AgentCombatClass : byte
    {
        Adaptive,
        Melee,
        Ranged,
        Magic,
        Summon
    }

    public struct AgentItemStack
    {
        public int ItemType;
        public int Stack;
        public byte Prefix;

        // Only non-combat items with per-item mod data are retained as full
        // Item instances. Combat items keep the legacy scalar representation.
        public Item ItemData;
        public ulong ItemDataFingerprint;

        public AgentItemStack(int itemType, int stack, byte prefix = 0)
        {
            ItemType = itemType;
            Stack = stack;
            Prefix = prefix;
            ItemData = null;
            ItemDataFingerprint = 0;
        }

        public AgentItemStack(Item item, bool calculateFingerprint = true)
        {
            ItemType = item == null || item.IsAir ? ItemID.None : item.type;
            Stack = item == null || item.IsAir ? 0 : item.stack;
            Prefix = item == null || item.IsAir ? (byte)0 : (byte)item.prefix;
            ItemData = CanPreserveItemData(item) ? item : null;
            ItemDataFingerprint = calculateFingerprint
                ? CalculateItemDataFingerprint(ItemData)
                : 0;
        }

        public bool IsEmpty => ItemType <= ItemID.None || Stack <= 0;

        public static bool CanPreserveItemData(Item item)
        {
            return item != null && !item.IsAir &&
                item.damage <= 0 &&
                item.shoot <= ProjectileID.None &&
                item.ammo <= 0 &&
                item.useAmmo <= 0 &&
                (item.ModItem != null || HasGlobalItemInstance(item));
        }

        private static bool HasGlobalItemInstance(Item item)
        {
            foreach (GlobalItem global in item.Globals)
                if (global != null)
                    return true;
            return false;
        }

        public static ulong CalculateItemDataFingerprint(Item item)
        {
            if (!CanPreserveItemData(item))
                return 0;

            try
            {
                TagCompound saved = ItemIO.Save(item);
                using (var stream = new MemoryStream())
                {
                    TagIO.ToStream(saved, stream, false);
                    ulong hash = 14695981039346656037UL;
                    byte[] data = stream.ToArray();
                    for (int i = 0; i < data.Length; i++)
                    {
                        hash ^= data[i];
                        hash *= 1099511628211UL;
                    }
                    return hash;
                }
            }
            catch
            {
                // ItemIO remains authoritative for persistence. A failed
                // fingerprint must not break the live Player update loop.
                return 0;
            }
        }

        public Item CreateItem()
        {
            if (IsEmpty)
                return new Item();

            if (ItemData != null && !ItemData.IsAir &&
                ItemData.type == ItemType && ItemData.prefix == Prefix &&
                CanPreserveItemData(ItemData))
            {
                if (ItemData.stack != Stack)
                    ItemData.stack = Stack;
                return ItemData;
            }

            return ItemType > ItemID.None && ItemType < ItemLoader.ItemCount
                ? new Item(ItemType, Stack, Prefix)
                : new Item();
        }

        public AgentItemStack Clone()
        {
            var clone = new AgentItemStack(ItemType, Stack, Prefix);
            if (ItemData != null && CanPreserveItemData(ItemData))
            {
                clone.ItemData = ItemData.Clone();
                clone.ItemDataFingerprint = CalculateItemDataFingerprint(clone.ItemData);
            }
            return clone;
        }
    }

    /// <summary>
    /// Persistent player-like state. This is deliberately separate from the
    /// NPC that currently renders and moves the agent in the Terraria world.
    /// </summary>
    public sealed class AgentCharacter
    {
        public const int InventorySlotCount = 50;
        public const int EquipmentSlotCount = 12;
        public const int MaximumStack = 9999;
        private const int SaveSchemaVersion = 5;

        private readonly AgentItemStack[] _inventory = new AgentItemStack[InventorySlotCount];
        private readonly AgentItemStack[] _equipment = new AgentItemStack[EquipmentSlotCount];
        private readonly HashSet<int> _knownTileTypes = new HashSet<int>();
        private readonly HashSet<int> _visitedRegions = new HashSet<int>();
        private readonly HashSet<int> _defeatedBossTypes = new HashSet<int>();
        private readonly HashSet<int> _searchedChestKeys = new HashSet<int>();
        private int _healingPotionCooldown;

        public string Id { get; private set; }
        public string Name { get; set; }
        public int Life { get; set; }
        public int MaxLife { get; set; }
        public int EffectiveMaxLife { get; set; }
        public int Mana { get; set; }
        public int MaxMana { get; set; }
        public int EffectiveMaxMana { get; set; }
        public AgentGoalType CurrentGoal { get; private set; }
        public int GoalItemType { get; private set; }
        public int GoalWorldX { get; private set; }
        public int GoalWorldY { get; private set; }
        public AgentProgressionStage ProgressionStage { get; private set; }
        public int ResourcesCollected { get; private set; }
        public int ItemsCrafted { get; private set; }
        public int BossesDefeated => _defeatedBossTypes.Count;
        public int SearchedChestCount => _searchedChestKeys.Count;
        public AgentCombatClass PreferredCombatClass => GetPreferredCombatClass();
        public int TorchCount => CountItem(ItemID.Torch);
        public int HealingPotionCount =>
            CountItem(ItemID.LesserHealingPotion) +
            CountItem(ItemID.HealingPotion) +
            CountItem(ItemID.GreaterHealingPotion) +
            CountItem(ItemID.SuperHealingPotion);
        public int HealingPotionCooldown => _healingPotionCooldown;
        public int EquippedDefense
        {
            get
            {
                int defense = 0;
                foreach (AgentItemStack item in _equipment)
                {
                    if (!item.IsEmpty && ContentSamples.ItemsByType[item.ItemType] != null)
                        defense += ContentSamples.ItemsByType[item.ItemType].defense;
                }
                return defense;
            }
        }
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
            EffectiveMaxLife = 100;
            Mana = 20;
            MaxMana = 20;
            EffectiveMaxMana = 20;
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

        public bool SetInventorySlot(int slot, int itemType, int stack, byte prefix = 0)
        {
            if (slot < 0 || slot >= _inventory.Length)
                return false;

            int itemMaxStack = GetMaximumStackForItem(itemType);
            AgentItemStack next = itemType > ItemID.None && stack > 0 && itemMaxStack > 0
                ? new AgentItemStack(itemType, Math.Min(itemMaxStack, stack), prefix)
                : default;

            AgentItemStack current = _inventory[slot];
            if (current.ItemType == next.ItemType && current.Prefix == next.Prefix)
            {
                if (current.Stack == next.Stack)
                    return false;
                current.Stack = next.Stack;
                if (current.ItemData != null)
                {
                    current.ItemData.stack = next.Stack;
                    current.ItemDataFingerprint =
                        AgentItemStack.CalculateItemDataFingerprint(current.ItemData);
                }
                _inventory[slot] = current;
                return true;
            }

            _inventory[slot] = next;
            return true;
        }

        public bool SetInventorySlot(
            int slot, Item item, bool refreshItemDataFingerprint = true)
        {
            if (slot < 0 || slot >= _inventory.Length)
                return false;

            AgentItemStack current = _inventory[slot];
            bool sameItemDataInstance = AgentItemStack.CanPreserveItemData(item) &&
                ReferenceEquals(current.ItemData, item);
            AgentItemStack next = new AgentItemStack(
                item, !sameItemDataInstance || refreshItemDataFingerprint);
            if (sameItemDataInstance && !refreshItemDataFingerprint)
                next.ItemDataFingerprint = current.ItemDataFingerprint;
            if (!next.IsEmpty)
            {
                int itemMaxStack = GetMaximumStackForItem(next.ItemType);
                if (itemMaxStack <= 0)
                    next = default;
                else if (next.Stack > itemMaxStack)
                {
                    next.Stack = itemMaxStack;
                    if (next.ItemData != null)
                        next.ItemData.stack = itemMaxStack;
                }
            }

            bool changed = current.ItemType != next.ItemType ||
                current.Stack != next.Stack ||
                current.Prefix != next.Prefix ||
                current.ItemDataFingerprint != next.ItemDataFingerprint;
            _inventory[slot] = next;
            return changed;
        }

        public bool SetEquipmentSlot(int slot, int itemType, int stack, byte prefix = 0)
        {
            if (slot < 0 || slot >= _equipment.Length)
                return false;

            int itemMaxStack = GetMaximumStackForItem(itemType);
            AgentItemStack next = itemType > ItemID.None && stack > 0 && itemMaxStack > 0
                ? new AgentItemStack(itemType, Math.Min(itemMaxStack, stack), prefix)
                : default;

            AgentItemStack current = _equipment[slot];
            if (current.ItemType == next.ItemType && current.Prefix == next.Prefix)
            {
                if (current.Stack == next.Stack)
                    return false;
                current.Stack = next.Stack;
                if (current.ItemData != null)
                {
                    current.ItemData.stack = next.Stack;
                    current.ItemDataFingerprint =
                        AgentItemStack.CalculateItemDataFingerprint(current.ItemData);
                }
                _equipment[slot] = current;
                return true;
            }

            _equipment[slot] = next;
            return true;
        }

        public bool SetEquipmentSlot(
            int slot, Item item, bool refreshItemDataFingerprint = true)
        {
            if (slot < 0 || slot >= _equipment.Length)
                return false;

            AgentItemStack current = _equipment[slot];
            bool sameItemDataInstance = AgentItemStack.CanPreserveItemData(item) &&
                ReferenceEquals(current.ItemData, item);
            AgentItemStack next = new AgentItemStack(
                item, !sameItemDataInstance || refreshItemDataFingerprint);
            if (sameItemDataInstance && !refreshItemDataFingerprint)
                next.ItemDataFingerprint = current.ItemDataFingerprint;
            if (!next.IsEmpty)
            {
                int itemMaxStack = GetMaximumStackForItem(next.ItemType);
                if (itemMaxStack <= 0)
                    next = default;
                else if (next.Stack > itemMaxStack)
                {
                    next.Stack = itemMaxStack;
                    if (next.ItemData != null)
                        next.ItemData.stack = itemMaxStack;
                }
            }

            bool changed = current.ItemType != next.ItemType ||
                current.Stack != next.Stack ||
                current.Prefix != next.Prefix ||
                current.ItemDataFingerprint != next.ItemDataFingerprint;
            _equipment[slot] = next;
            return changed;
        }

        public int FindInventorySlot(int itemType)
        {
            if (itemType <= ItemID.None)
                return -1;

            for (int i = 0; i < _inventory.Length; i++)
                if (!_inventory[i].IsEmpty && _inventory[i].ItemType == itemType)
                    return i;

            return -1;
        }

        public bool MoveInventorySlot(int source, int destination)
        {
            if (source < 0 || source >= _inventory.Length ||
                destination < 0 || destination >= _inventory.Length ||
                source == destination)
                return false;

            AgentItemStack item = _inventory[source];
            _inventory[source] = _inventory[destination];
            _inventory[destination] = item;
            return true;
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

                foreach (AgentItemStack item in _equipment)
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

                foreach (AgentItemStack item in _equipment)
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

        private static int GetMaximumStackForItem(int itemType)
        {
            if (itemType <= ItemID.None)
                return 0;

            // Preserve legacy stored IDs if a dependent mod is currently unavailable.
            if (itemType >= ItemLoader.ItemCount)
                return MaximumStack;

            Item sample = ContentSamples.ItemsByType[itemType];
            if (sample == null)
                return MaximumStack;

            return Math.Max(1, Math.Min(MaximumStack, sample.maxStack));
        }

        public bool CanAcceptItem(int itemType, int amount, byte prefix = 0)
        {
            if (itemType <= ItemID.None || amount <= 0)
                return false;

            int itemMaxStack = GetMaximumStackForItem(itemType);
            if (itemMaxStack <= 0)
                return false;

            long availableCapacity = 0;
            for (int i = 0; i < _inventory.Length; i++)
            {
                AgentItemStack slot = _inventory[i];
                if (slot.IsEmpty)
                    availableCapacity += itemMaxStack;
                else if (slot.ItemData == null &&
                    slot.ItemType == itemType && slot.Prefix == prefix &&
                    slot.Stack < itemMaxStack)
                    availableCapacity += itemMaxStack - slot.Stack;

                if (availableCapacity >= amount)
                    return true;
            }

            return false;
        }

        public int TryAddItem(int itemType, int amount, byte prefix = 0)
        {
            if (itemType <= ItemID.None || amount <= 0)
                return 0;

            int itemMaxStack = GetMaximumStackForItem(itemType);
            if (itemMaxStack <= 0)
                return 0;

            int remaining = Math.Min(amount, InventorySlotCount * itemMaxStack);
            int original = remaining;

            for (int i = 0; i < _inventory.Length && remaining > 0; i++)
            {
                AgentItemStack slot = _inventory[i];
                if (slot.IsEmpty || slot.ItemData != null ||
                    slot.ItemType != itemType || slot.Prefix != prefix ||
                    slot.Stack >= itemMaxStack)
                    continue;

                int accepted = Math.Min(remaining, itemMaxStack - slot.Stack);
                slot.Stack += accepted;
                _inventory[i] = slot;
                remaining -= accepted;
            }

            for (int i = 0; i < _inventory.Length && remaining > 0; i++)
            {
                if (!_inventory[i].IsEmpty)
                    continue;

                int accepted = Math.Min(remaining, itemMaxStack);
                _inventory[i] = new AgentItemStack(itemType, accepted, prefix);
                remaining -= accepted;
            }

            int added = original - remaining;
            if (added > 0)
                ResourcesCollected += added;

            return added;
        }

        public bool CanAcceptItem(Item item)
        {
            if (item == null || item.IsAir || item.stack <= 0)
                return false;

            if (!AgentItemStack.CanPreserveItemData(item))
                return CanAcceptItem(item.type, item.stack, (byte)item.prefix);

            int itemMaxStack = GetMaximumStackForItem(item.type);
            if (itemMaxStack <= 0)
                return false;

            int emptySlots = 0;
            foreach (AgentItemStack slot in _inventory)
                if (slot.IsEmpty)
                    emptySlots++;
            return (long)emptySlots * itemMaxStack >= item.stack;
        }

        public int TryAddItem(Item item)
        {
            if (item == null || item.IsAir || item.stack <= 0)
                return 0;

            if (!AgentItemStack.CanPreserveItemData(item))
                return TryAddItem(item.type, item.stack, (byte)item.prefix);

            int itemMaxStack = GetMaximumStackForItem(item.type);
            if (itemMaxStack <= 0)
                return 0;

            int remaining = Math.Min(item.stack, InventorySlotCount * itemMaxStack);
            int original = remaining;

            // This overload takes ownership of the supplied post-hook Item.
            // Keep the original instance in the final slot so its exact ModItem/
            // GlobalItem state survives; only clone when a stack must be split.
            // Each per-entity data-bearing stack remains isolated (never merged).
            for (int i = 0; i < _inventory.Length && remaining > 0; i++)
            {
                if (!_inventory[i].IsEmpty)
                    continue;

                int accepted = Math.Min(remaining, itemMaxStack);
                Item stored = remaining > accepted ? item.Clone() : item;
                stored.stack = accepted;
                _inventory[i] = new AgentItemStack(stored);
                remaining -= accepted;
            }

            int added = original - remaining;
            if (added > 0)
                ResourcesCollected += added;
            return added;
        }

        /// <summary>
        /// Adds a complete stack or leaves the inventory unchanged. Crafting uses this
        /// after recipe hooks have produced the final output item.
        /// </summary>
        public bool TryAddItemExact(int itemType, int amount, byte prefix = 0)
        {
            if (!CanAcceptItem(itemType, amount, prefix))
                return false;

            AgentItemStack[] inventoryBefore = CaptureInventorySnapshot();
            int resourcesBefore = ResourcesCollected;
            int added = TryAddItem(itemType, amount, prefix);
            if (added == amount)
                return true;

            RestoreInventorySnapshot(inventoryBefore);
            ResourcesCollected = resourcesBefore;
            return false;
        }

        public bool TryAddItemExact(Item item)
        {
            if (!CanAcceptItem(item))
                return false;

            AgentItemStack[] inventoryBefore = CaptureInventorySnapshot();
            int resourcesBefore = ResourcesCollected;
            int amount = item.stack;
            int added = TryAddItem(item);
            if (added == amount)
                return true;

            RestoreInventorySnapshot(inventoryBefore);
            ResourcesCollected = resourcesBefore;
            return false;
        }

        internal AgentItemStack[] CaptureInventorySnapshot()
        {
            var snapshot = new AgentItemStack[_inventory.Length];
            for (int i = 0; i < _inventory.Length; i++)
                snapshot[i] = _inventory[i].Clone();
            return snapshot;
        }

        internal void RestoreInventorySnapshot(AgentItemStack[] snapshot)
        {
            if (snapshot == null || snapshot.Length != _inventory.Length)
                throw new ArgumentException("Inventory snapshot has an invalid slot count.", nameof(snapshot));

            Array.Copy(snapshot, _inventory, _inventory.Length);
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
                else if (slot.ItemData != null)
                {
                    slot.ItemData.stack = slot.Stack;
                    slot.ItemDataFingerprint =
                        AgentItemStack.CalculateItemDataFingerprint(slot.ItemData);
                }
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

        public static bool IsItemAvailableAtDifficulty(
            Item item, bool expertMode, bool masterMode)
        {
            return item != null && !item.IsAir &&
                (!item.expertOnly || expertMode) &&
                (!item.masterOnly || masterMode);
        }

        private static bool IsItemAvailableInCurrentWorld(Item item) =>
            IsItemAvailableAtDifficulty(item, Main.expertMode, Main.masterMode);

        public int TryAutoEquipBest() => TryAutoEquipBest(null);

        public int TryAutoEquipBest(Player player)
        {
            int changes = 0;
            for (int pass = 0; pass < EquipmentSlotCount; pass++)
            {
                int bestInventorySlot = -1;
                int bestEquipmentSlot = -1;
                long bestUpgrade = 0;

                for (int inventorySlot = 0; inventorySlot < _inventory.Length; inventorySlot++)
                {
                    AgentItemStack stack = _inventory[inventorySlot];
                    if (stack.IsEmpty || stack.ItemType >= ItemLoader.ItemCount)
                        continue;

                    Item sample = ContentSamples.ItemsByType[stack.ItemType];
                    if (sample == null || sample.vanity ||
                        !IsItemAvailableInCurrentWorld(sample))
                        continue;

                    if (sample.damage > 0 && !sample.consumable && sample.ammo <= 0 &&
                        !IsWeaponAvailable(sample))
                        continue;

                    int equipmentSlot = GetPreferredEquipmentSlot(sample);
                    if (equipmentSlot < 0)
                        continue;

                    if (sample.accessory)
                    {
                        for (int candidateSlot = 3; candidateSlot <= 9; candidateSlot++)
                        {
                            if (!CanEquipAccessoryInSlot(player, stack.ItemType, candidateSlot))
                                continue;

                            long upgrade = GetAccessoryLoadoutUpgradeScore(
                                stack.ItemType, candidateSlot);
                            if (upgrade > bestUpgrade)
                            {
                                bestUpgrade = upgrade;
                                bestInventorySlot = inventorySlot;
                                bestEquipmentSlot = candidateSlot;
                            }
                        }
                        continue;
                    }

                    long upgradeScore = equipmentSlot <= 2
                        ? GetArmorBuildUpgradeScore(equipmentSlot, stack.ItemType) +
                            GetArmorSetAssemblyPotentialScore(
                                equipmentSlot, stack.ItemType, out _)
                        : (equipmentSlot == 10
                            ? GetWeaponLoadoutScore(stack.ItemType) -
                                GetWeaponLoadoutScore(_equipment[equipmentSlot].ItemType)
                            : GetEquipmentScore(stack.ItemType, equipmentSlot) -
                                GetEquipmentScore(_equipment[equipmentSlot].ItemType, equipmentSlot));
                    if (upgradeScore > bestUpgrade)
                    {
                        bestUpgrade = upgradeScore;
                        bestInventorySlot = inventorySlot;
                        bestEquipmentSlot = equipmentSlot;
                    }
                }

                if (bestInventorySlot < 0 || bestEquipmentSlot < 0 ||
                    !TryEquip(bestEquipmentSlot, bestInventorySlot))
                    break;

                if (player is AgentPlayerAvatar avatar &&
                    ReferenceEquals(avatar.Brain?.Character, this))
                    avatar.SynchronizeCharacter(this);

                changes++;
            }

            return changes;
        }

        public bool CanEquipAccessoryInSlot(Player player, int itemType, int equipmentSlot)
        {
            if (itemType <= ItemID.None || itemType >= ItemLoader.ItemCount ||
                equipmentSlot < 3 || equipmentSlot > 9)
                return false;

            Item candidate = new Item(itemType);
            if (candidate == null || candidate.IsAir || !candidate.accessory || candidate.vanity ||
                !IsItemAvailableInCurrentWorld(candidate))
                return false;

            if (player != null && !player.IsItemSlotUnlockedAndUsable(equipmentSlot))
                return false;

            if (player != null &&
                !ItemLoader.CanEquipAccessory(player, candidate, equipmentSlot, false))
                return false;

            for (int otherSlot = 3; otherSlot <= 9; otherSlot++)
            {
                if (otherSlot == equipmentSlot || _equipment[otherSlot].IsEmpty)
                    continue;

                Item equippedItem = _equipment[otherSlot].CreateItem();
                if (equippedItem.type == candidate.type ||
                    (equippedItem.wingSlot > 0 && candidate.wingSlot > 0))
                    return false;

                if (player != null &&
                    (!ItemLoader.CanAccessoryBeEquippedWith(player, equippedItem, candidate) ||
                     !ItemLoader.CanAccessoryBeEquippedWith(player, candidate, equippedItem)))
                    return false;
            }

            return true;
        }

        [Flags]
        private enum UtilityAccessoryTags : ushort
        {
            None = 0,
            Wings = 1 << 0,
            Boots = 1 << 1,
            Jump = 1 << 2,
            GroundMobility = 1 << 3,
            Protection = 1 << 4,
            Immunity = 1 << 5,
            Regeneration = 1 << 6,
            Environmental = 1 << 7,
            FallSafety = 1 << 8
        }

        // This profile deliberately covers movement, survival and environmental
        // utility only. It does not award synergy for attack/damage accessories.
        private static readonly Dictionary<int, UtilityAccessoryTags> VanillaUtilityAccessoryTags =
            CreateVanillaUtilityAccessoryTags();

        private static Dictionary<int, UtilityAccessoryTags> CreateVanillaUtilityAccessoryTags()
        {
            var tags = new Dictionary<int, UtilityAccessoryTags>();
            AddUtilityAccessoryTags(tags, UtilityAccessoryTags.Boots,
                "HermesBoots", "FlurryBoots", "SailfishBoots", "SandBoots",
                "DuneriderBoots", "RocketBoots", "SpectreBoots", "LightningBoots",
                "FrostsparkBoots", "TerrasparkBoots", "AmphibianBoots", "FairyBoots",
                "HellfireTreads", "FlameWakerBoots", "WaterWalkingBoots",
                "ObsidianWaterWalkingBoots", "LavaWaders");
            AddUtilityAccessoryTags(tags, UtilityAccessoryTags.Jump,
                "CloudinaBottle", "BlizzardinaBottle", "SandstorminaBottle",
                "TsunamiInABottle", "FartinaJar", "BundleofBalloons", "CloudinaBalloon",
                "BalloonPufferfish", "ShinyRedBalloon", "HoneyBalloon",
                "FrogLeg", "FrogGear", "AmphibianBoots");
            AddUtilityAccessoryTags(tags, UtilityAccessoryTags.GroundMobility,
                "Magiluminescence", "AnkletoftheWind", "Tabi", "MasterNinjaGear",
                "ClimbingClaws", "ShoeSpikes", "TigerClimbingGear",
                "IceSkates", "FrogFlipper");
            AddUtilityAccessoryTags(tags, UtilityAccessoryTags.Protection,
                "WormScarf", "BrainOfConfusion", "FrozenTurtleShell",
                "CharmofMyths", "CrossNecklace", "StarVeil",
                "CobaltShield", "ObsidianShield", "AnkhShield",
                "FrozenShield", "HeroShield", "PaladinsShield", "Shackle");
            AddUtilityAccessoryTags(tags, UtilityAccessoryTags.Immunity,
                "AnkhCharm", "AnkhShield", "ObsidianShield", "Bezoar", "Vitamins",
                "Nazar", "ArmorPolish", "TrifoldMap", "FastClock", "Megaphone",
                "Blindfold", "ArcticDivingGear", "MoltenCharm", "LavaWaders",
                "TerrasparkBoots");
            AddUtilityAccessoryTags(tags, UtilityAccessoryTags.Regeneration,
                "BandofRegeneration", "CharmofMyths", "ShinyStone");
            AddUtilityAccessoryTags(tags, UtilityAccessoryTags.Environmental,
                "ArcticDivingGear", "DivingGear", "JellyfishDivingGear",
                "ObsidianWaterWalkingBoots", "WaterWalkingBoots", "LavaWaders",
                "MoltenCharm", "TerrasparkBoots", "Flipper", "FrogFlipper",
                "NeptuneShell", "MoonShell", "IceSkates");
            AddUtilityAccessoryTags(tags, UtilityAccessoryTags.FallSafety,
                "LuckyHorseshoe", "BundleofBalloons", "BalloonPufferfish",
                "ShinyRedBalloon", "HoneyBalloon", "CloudinaBalloon");
            return tags;
        }

        private static void AddUtilityAccessoryTags(
            Dictionary<int, UtilityAccessoryTags> tags,
            UtilityAccessoryTags utilityTags, params string[] itemIdNames)
        {
            foreach (string itemIdName in itemIdNames)
            {
                int itemType = GetVanillaItemType(itemIdName);
                if (itemType <= ItemID.None)
                    continue;

                if (tags.TryGetValue(itemType, out UtilityAccessoryTags current))
                    tags[itemType] = current | utilityTags;
                else
                    tags[itemType] = utilityTags;
            }
        }

        public static bool ValidateVanillaUtilityAccessoryCatalog(out string diagnostic)
        {
            foreach (KeyValuePair<int, UtilityAccessoryTags> entry in VanillaUtilityAccessoryTags)
            {
                if (entry.Key <= ItemID.None || entry.Key >= ItemLoader.ItemCount ||
                    entry.Value == UtilityAccessoryTags.None)
                {
                    diagnostic = "Invalid utility accessory registry entry for item " + entry.Key + ".";
                    return false;
                }

                Item sample = ContentSamples.ItemsByType[entry.Key];
                if (sample == null || sample.IsAir || !sample.accessory)
                {
                    diagnostic = "Utility profile item " + entry.Key +
                        " is not a loaded accessory in the current content catalog.";
                    return false;
                }
            }

            diagnostic = "Validated " + VanillaUtilityAccessoryTags.Count +
                " vanilla movement/survival accessory profiles.";
            return VanillaUtilityAccessoryTags.Count > 0;
        }

        private static UtilityAccessoryTags GetUtilityAccessoryTags(int itemType)
        {
            if (itemType <= ItemID.None || itemType >= ItemLoader.ItemCount)
                return UtilityAccessoryTags.None;

            UtilityAccessoryTags tags = VanillaUtilityAccessoryTags.TryGetValue(
                itemType, out UtilityAccessoryTags registered)
                ? registered
                : UtilityAccessoryTags.None;

            Item sample = ContentSamples.ItemsByType[itemType];
            if (sample != null && sample.wingSlot > 0)
                tags |= UtilityAccessoryTags.Wings;

            return tags;
        }

        private static long GetUtilityAccessoryPairSynergy(
            UtilityAccessoryTags left, UtilityAccessoryTags right,
            long leftBaseScore, long rightBaseScore)
        {
            if (left == UtilityAccessoryTags.None || right == UtilityAccessoryTags.None)
                return 0L;

            long smallerScore = Math.Min(leftBaseScore, rightBaseScore);
            if (smallerScore <= 0)
                return 0L;

            bool wingsAndBoots = HasUtilityTagPair(
                left, right, UtilityAccessoryTags.Wings, UtilityAccessoryTags.Boots);
            bool wingsAndJump = HasUtilityTagPair(
                left, right, UtilityAccessoryTags.Wings, UtilityAccessoryTags.Jump);
            bool bootsAndJump = HasUtilityTagPair(
                left, right, UtilityAccessoryTags.Boots, UtilityAccessoryTags.Jump);
            bool mobilityAndWings = HasUtilityTagPair(
                left, right, UtilityAccessoryTags.GroundMobility, UtilityAccessoryTags.Wings);
            bool mobilityAndBoots = HasUtilityTagPair(
                left, right, UtilityAccessoryTags.GroundMobility, UtilityAccessoryTags.Boots);
            bool protectionAndImmunity = HasUtilityTagPair(
                left, right, UtilityAccessoryTags.Protection, UtilityAccessoryTags.Immunity);
            bool protectionAndRegeneration = HasUtilityTagPair(
                left, right, UtilityAccessoryTags.Protection, UtilityAccessoryTags.Regeneration);
            bool environmentAndWings = HasUtilityTagPair(
                left, right, UtilityAccessoryTags.Environmental, UtilityAccessoryTags.Wings);
            bool environmentAndBoots = HasUtilityTagPair(
                left, right, UtilityAccessoryTags.Environmental, UtilityAccessoryTags.Boots);
            bool fallSafetyAndJump = HasUtilityTagPair(
                left, right, UtilityAccessoryTags.FallSafety, UtilityAccessoryTags.Jump);
            bool fallSafetyAndMobility = HasUtilityTagPair(
                left, right, UtilityAccessoryTags.FallSafety, UtilityAccessoryTags.GroundMobility);
            bool mobilityAndJump = HasUtilityTagPair(
                left, right, UtilityAccessoryTags.GroundMobility, UtilityAccessoryTags.Jump);
            bool immunityAndEnvironmental = HasUtilityTagPair(
                left, right, UtilityAccessoryTags.Immunity, UtilityAccessoryTags.Environmental);
            bool protectionAndFallSafety = HasUtilityTagPair(
                left, right, UtilityAccessoryTags.Protection, UtilityAccessoryTags.FallSafety);
            bool regenerationAndImmunity = HasUtilityTagPair(
                left, right, UtilityAccessoryTags.Regeneration, UtilityAccessoryTags.Immunity);

            long synergy = 0L;
            if (wingsAndBoots)
                synergy += smallerScore * 8L / 100L;
            if (wingsAndJump || bootsAndJump)
                synergy += smallerScore * 4L / 100L;
            if (mobilityAndWings || mobilityAndBoots)
                synergy += smallerScore * 3L / 100L;
            if (protectionAndImmunity)
                synergy += smallerScore * 5L / 100L;
            if (protectionAndRegeneration)
                synergy += smallerScore * 4L / 100L;
            if (mobilityAndJump)
                synergy += smallerScore * 3L / 100L;
            if (immunityAndEnvironmental)
                synergy += smallerScore * 3L / 100L;
            if (regenerationAndImmunity)
                synergy += smallerScore * 2L / 100L;
            if (protectionAndFallSafety)
                synergy += smallerScore * 2L / 100L;
            if (environmentAndWings || environmentAndBoots)
                synergy += smallerScore * 2L / 100L;
            if (fallSafetyAndJump || fallSafetyAndMobility)
                synergy += smallerScore * 2L / 100L;

            return synergy;
        }

        private static bool HasUtilityTagPair(
            UtilityAccessoryTags left, UtilityAccessoryTags right,
            UtilityAccessoryTags first, UtilityAccessoryTags second)
        {
            return ((left & first) != 0 && (right & second) != 0) ||
                ((left & second) != 0 && (right & first) != 0);
        }

        private long GetAccessoryConfigurationScore(int replacementSlot, int replacementItemType)
        {
            var baseScores = new long[7];
            var utilityTags = new UtilityAccessoryTags[7];
            long totalBaseScore = 0L;

            for (int index = 0; index < baseScores.Length; index++)
            {
                int slot = index + 3;
                int itemType = slot == replacementSlot
                    ? replacementItemType
                    : _equipment[slot].ItemType;
                if (itemType <= ItemID.None || itemType >= ItemLoader.ItemCount)
                    continue;

                Item sample = ContentSamples.ItemsByType[itemType];
                if (sample == null || !sample.accessory || sample.vanity)
                    continue;

                baseScores[index] = GetAccessoryLoadoutScore(itemType);
                utilityTags[index] = GetUtilityAccessoryTags(itemType);
                totalBaseScore += baseScores[index];
            }

            long synergyScore = 0L;
            for (int left = 0; left < baseScores.Length; left++)
            {
                if (utilityTags[left] == UtilityAccessoryTags.None)
                    continue;

                for (int right = left + 1; right < baseScores.Length; right++)
                {
                    if (utilityTags[right] == UtilityAccessoryTags.None)
                        continue;

                    synergyScore += GetUtilityAccessoryPairSynergy(
                        utilityTags[left], utilityTags[right],
                        baseScores[left], baseScores[right]);
                }
            }

            // Prevent a crowded utility loadout from receiving an unbounded
            // additive bonus just because several tags overlap.
            long synergyCap = totalBaseScore / 5L;
            return totalBaseScore + Math.Min(synergyScore, synergyCap);
        }

        public long GetAccessoryLoadoutUpgradeScore(int itemType, int replacingSlot)
        {
            if (replacingSlot < 3 || replacingSlot > 9)
                return 0L;

            long currentScore = GetAccessoryConfigurationScore(-1, ItemID.None);
            long candidateScore = GetAccessoryConfigurationScore(replacingSlot, itemType);
            return candidateScore - currentScore;
        }

        public long GetAccessoryLoadoutScore(int itemType) =>
            GetAccessoryLoadoutScoreForItem(itemType, PreferredCombatClass);

        public static long GetAccessoryLoadoutScoreForItem(
            int itemType, AgentCombatClass preferredCombatClass)
        {
            long score = GetEquipmentScore(itemType, 3);
            if (score <= 0 || preferredCombatClass == AgentCombatClass.Adaptive)
                return score;

            AgentCombatClass accessoryClass = GetCombatClassForAccessory(
                itemType > ItemID.None && itemType < ItemLoader.ItemCount
                    ? ContentSamples.ItemsByType[itemType]
                    : null);

            if (accessoryClass == AgentCombatClass.Adaptive)
                return score;

            return accessoryClass == preferredCombatClass
                ? score * 115L / 100L
                : score * 90L / 100L;
        }

        public static AgentCombatClass GetCombatClassForAccessory(Item item)
        {
            if (item == null || !item.accessory)
                return AgentCombatClass.Adaptive;

            if (item.DamageType == DamageClass.Melee ||
                item.DamageType == DamageClass.MeleeNoSpeed)
                return AgentCombatClass.Melee;
            if (item.DamageType == DamageClass.Ranged)
                return AgentCombatClass.Ranged;
            if (item.DamageType == DamageClass.Magic)
                return AgentCombatClass.Magic;
            if (item.DamageType == DamageClass.Summon)
                return AgentCombatClass.Summon;

            switch (item.type)
            {
                case ItemID.WarriorEmblem:
                case ItemID.MechanicalGlove:
                case ItemID.FireGauntlet:
                    return AgentCombatClass.Melee;

                case ItemID.RangerEmblem:
                case ItemID.SniperScope:
                case ItemID.MagicQuiver:
                    return AgentCombatClass.Ranged;

                case ItemID.SorcererEmblem:
                case ItemID.CelestialEmblem:
                    return AgentCombatClass.Magic;

                case ItemID.SummonerEmblem:
                case ItemID.PygmyNecklace:
                case ItemID.NecromanticScroll:
                case ItemID.PapyrusScarab:
                    return AgentCombatClass.Summon;

                default:
                    return AgentCombatClass.Adaptive;
            }
        }

        public int TryAutoEquipBestArmor(Player player)
        {
            int changes = 0;
            for (int pass = 0; pass < 3; pass++)
            {
                int bestInventorySlot = -1;
                int bestEquipmentSlot = -1;
                long bestUpgrade = 0;

                for (int inventorySlot = 0; inventorySlot < _inventory.Length; inventorySlot++)
                {
                    AgentItemStack stack = _inventory[inventorySlot];
                    if (stack.IsEmpty || stack.ItemType >= ItemLoader.ItemCount)
                        continue;

                    Item sample = ContentSamples.ItemsByType[stack.ItemType];
                    if (sample == null || sample.vanity || sample.defense <= 0 ||
                        !IsItemAvailableInCurrentWorld(sample))
                        continue;

                    int equipmentSlot = GetPreferredEquipmentSlot(sample);
                    if (equipmentSlot < 0 || equipmentSlot > 2)
                        continue;

                    long upgrade = GetArmorBuildUpgradeScore(equipmentSlot, stack.ItemType) +
                        GetArmorSetAssemblyPotentialScore(
                            equipmentSlot, stack.ItemType, out _);
                    if (upgrade > bestUpgrade)
                    {
                        bestUpgrade = upgrade;
                        bestInventorySlot = inventorySlot;
                        bestEquipmentSlot = equipmentSlot;
                    }
                }

                if (bestInventorySlot < 0 || bestEquipmentSlot < 0 ||
                    !TryEquip(bestEquipmentSlot, bestInventorySlot))
                    break;

                if (player is AgentPlayerAvatar avatar &&
                    ReferenceEquals(avatar.Brain?.Character, this))
                    avatar.SynchronizeCharacter(this);

                changes++;
            }

            return changes;
        }

        private static int GetPreferredEquipmentSlot(Item item)
        {
            if (item.pick > 0 || item.axe > 0 || item.hammer > 0)
                return 11;
            if (item.headSlot >= 0 && item.defense > 0)
                return 0;
            if (item.bodySlot >= 0 && item.defense > 0)
                return 1;
            if (item.legSlot >= 0 && item.defense > 0)
                return 2;
            if (item.accessory)
                return 3;
            if (item.damage > 0 && !item.consumable && item.ammo <= 0)
                return 10;
            return -1;
        }

        public static long GetEquipmentScoreForSlot(int itemType, int equipmentSlot)
        {
            if (equipmentSlot < 0 || equipmentSlot >= EquipmentSlotCount)
                return 0;
            return GetEquipmentScore(itemType, equipmentSlot);
        }

        // Relative survival-preservation weights, expressed on the same rough scale
        // as armor defense. They prioritize protective set effects but do not
        // claim to simulate all vanilla Player.UpdateArmorSets behavior.
        private static readonly (int Head, int Body, int Legs, long BonusScore)[] BaseVanillaArmorSetBonuses =
        {
            // Early-game wood sets all gain their small full-set defense bonus.
            (ItemID.WoodHelmet, ItemID.WoodBreastplate, ItemID.WoodGreaves, 100000L),
            (ItemID.BorealWoodHelmet, ItemID.BorealWoodBreastplate, ItemID.BorealWoodGreaves, 100000L),
            (ItemID.EbonwoodHelmet, ItemID.EbonwoodBreastplate, ItemID.EbonwoodGreaves, 100000L),
            (ItemID.ShadewoodHelmet, ItemID.ShadewoodBreastplate, ItemID.ShadewoodGreaves, 100000L),

            // Pre-Hardmode defensive and utility sets.
            (ItemID.MoltenHelmet, ItemID.MoltenBreastplate, ItemID.MoltenGreaves, 200000L),
            (ItemID.JungleHat, ItemID.JungleShirt, ItemID.JunglePants, 150000L),
            (ItemID.MeteorHelmet, ItemID.MeteorSuit, ItemID.MeteorLeggings, 150000L),
            (ItemID.CrimsonHelmet, ItemID.CrimsonScalemail, ItemID.CrimsonGreaves, 450000L),
            (ItemID.BeeHeadgear, ItemID.BeeBreastplate, ItemID.BeeGreaves, 150000L),
            (ItemID.ObsidianHelm, ItemID.ObsidianShirt, ItemID.ObsidianPants, 150000L),

            // Hardmode sets with multiple interchangeable headpieces.
            (ItemID.CobaltHelmet, ItemID.CobaltBreastplate, ItemID.CobaltLeggings, 150000L),
            (ItemID.CobaltMask, ItemID.CobaltBreastplate, ItemID.CobaltLeggings, 150000L),
            (ItemID.CobaltHat, ItemID.CobaltBreastplate, ItemID.CobaltLeggings, 150000L),
            (ItemID.PalladiumMask, ItemID.PalladiumBreastplate, ItemID.PalladiumLeggings, 650000L),
            (ItemID.PalladiumHelmet, ItemID.PalladiumBreastplate, ItemID.PalladiumLeggings, 650000L),
            (ItemID.PalladiumHeadgear, ItemID.PalladiumBreastplate, ItemID.PalladiumLeggings, 650000L),
            (ItemID.MythrilHelmet, ItemID.MythrilChainmail, ItemID.MythrilGreaves, 150000L),
            (ItemID.MythrilHat, ItemID.MythrilChainmail, ItemID.MythrilGreaves, 150000L),
            (ItemID.MythrilHood, ItemID.MythrilChainmail, ItemID.MythrilGreaves, 150000L),
            (ItemID.OrichalcumMask, ItemID.OrichalcumBreastplate, ItemID.OrichalcumLeggings, 150000L),
            (ItemID.OrichalcumHelmet, ItemID.OrichalcumBreastplate, ItemID.OrichalcumLeggings, 150000L),
            (ItemID.OrichalcumHeadgear, ItemID.OrichalcumBreastplate, ItemID.OrichalcumLeggings, 150000L),
            (ItemID.AdamantiteHelmet, ItemID.AdamantiteBreastplate, ItemID.AdamantiteLeggings, 150000L),
            (ItemID.AdamantiteMask, ItemID.AdamantiteBreastplate, ItemID.AdamantiteLeggings, 150000L),
            (ItemID.AdamantiteHeadgear, ItemID.AdamantiteBreastplate, ItemID.AdamantiteLeggings, 150000L),
            (ItemID.TitaniumHelmet, ItemID.TitaniumBreastplate, ItemID.TitaniumLeggings, 650000L),
            (ItemID.TitaniumMask, ItemID.TitaniumBreastplate, ItemID.TitaniumLeggings, 650000L),
            (ItemID.TitaniumHeadgear, ItemID.TitaniumBreastplate, ItemID.TitaniumLeggings, 650000L),
            (ItemID.FrostHelmet, ItemID.FrostBreastplate, ItemID.FrostLeggings, 100000L),
            (ItemID.SpiderMask, ItemID.SpiderBreastplate, ItemID.SpiderGreaves, 150000L),
            (ItemID.AncientBattleArmorHat, ItemID.AncientBattleArmorShirt, ItemID.AncientBattleArmorPants, 150000L),

            // Chlorophyte offers four headpiece variants.
            (ItemID.ChlorophyteMask, ItemID.ChlorophytePlateMail, ItemID.ChlorophyteGreaves, 100000L),
            (ItemID.ChlorophyteHelmet, ItemID.ChlorophytePlateMail, ItemID.ChlorophyteGreaves, 100000L),
            (ItemID.ChlorophyteHeadgear, ItemID.ChlorophytePlateMail, ItemID.ChlorophyteGreaves, 100000L),

            // Later progression sets.
            (ItemID.TurtleHelmet, ItemID.TurtleScaleMail, ItemID.TurtleLeggings, 950000L),
            (ItemID.BeetleHelmet, ItemID.BeetleScaleMail, ItemID.BeetleLeggings, 250000L),
            (ItemID.BeetleHelmet, ItemID.BeetleShell, ItemID.BeetleLeggings, 1400000L),
            (ItemID.SpectreHood, ItemID.SpectreRobe, ItemID.SpectrePants, 700000L),
            (ItemID.SpectreMask, ItemID.SpectreRobe, ItemID.SpectrePants, 150000L),
            (ItemID.ShroomiteHelmet, ItemID.ShroomiteBreastplate, ItemID.ShroomiteLeggings, 100000L),
            (ItemID.ShroomiteMask, ItemID.ShroomiteBreastplate, ItemID.ShroomiteLeggings, 100000L),
            (ItemID.ShroomiteHeadgear, ItemID.ShroomiteBreastplate, ItemID.ShroomiteLeggings, 100000L),
            (ItemID.TikiMask, ItemID.TikiShirt, ItemID.TikiPants, 100000L),
            (ItemID.SpookyHelmet, ItemID.SpookyBreastplate, ItemID.SpookyLeggings, 100000L),
            (ItemID.SolarFlareHelmet, ItemID.SolarFlareBreastplate, ItemID.SolarFlareLeggings, 1400000L),
            (ItemID.VortexHelmet, ItemID.VortexBreastplate, ItemID.VortexLeggings, 100000L),
            (ItemID.NebulaHelmet, ItemID.NebulaBreastplate, ItemID.NebulaLeggings, 200000L),
            (ItemID.StardustHelmet, ItemID.StardustBreastplate, ItemID.StardustLeggings, 100000L)
        };

        // Additional vanilla-only combinations are resolved by ItemID field name.
        // This keeps this catalog tolerant of a content ID absent from an older
        // Terraria/tModLoader branch while avoiding magic numeric item IDs.
        private static readonly (int Head, int Body, int Legs, long BonusScore)[] VanillaArmorSetBonuses =
            CreateVanillaArmorSetBonuses();

        private static (int Head, int Body, int Legs, long BonusScore)[] CreateVanillaArmorSetBonuses()
        {
            var sets = new List<(int Head, int Body, int Legs, long BonusScore)>(
                BaseVanillaArmorSetBonuses);

            // These vanilla pieces deliberately complete mixed set variants.
            AddVanillaArmorSetFamily(sets,
                new[] { "ShadowHelmet", "AncientShadowHelmet" },
                new[] { "ShadowScalemail", "AncientShadowScalemail" },
                new[] { "ShadowGreaves", "AncientShadowGreaves" }, 200000L);
            AddVanillaArmorSetFamily(sets,
                new[] { "EskimoHood", "PinkEskimoHood" },
                new[] { "EskimoCoat", "PinkEskimoCoat" },
                new[] { "EskimoPants", "PinkEskimoPants" }, 300000L);

            // Ash Wood is a full vanilla armor family introduced in later Terraria versions.
            AddVanillaArmorSetFamily(sets,
                new[] { "AshWoodHelmet" },
                new[] { "AshWoodBreastplate" },
                new[] { "AshWoodGreaves" }, 350000L);

            // Early wood tiers and their matching defensive pieces.
            AddVanillaArmorSetFamily(sets,
                new[] { "RichMahoganyHelmet" },
                new[] { "RichMahoganyBreastplate" },
                new[] { "RichMahoganyGreaves" }, 350000L);
            AddVanillaArmorSetFamily(sets,
                new[] { "PalmWoodHelmet" },
                new[] { "PalmWoodBreastplate" },
                new[] { "PalmWoodGreaves" }, 350000L);
            AddVanillaArmorSetFamily(sets,
                new[] { "PearlwoodHelmet" },
                new[] { "PearlwoodBreastplate" },
                new[] { "PearlwoodGreaves" }, 400000L);

            // Early ore armor. Ancient Iron/Gold helmets belong to their
            // corresponding normal armor family.
            AddVanillaArmorSetFamily(sets,
                new[] { "CopperHelmet" }, new[] { "CopperChainmail" },
                new[] { "CopperGreaves" }, 300000L);
            AddVanillaArmorSetFamily(sets,
                new[] { "TinHelmet" }, new[] { "TinChainmail" },
                new[] { "TinGreaves" }, 300000L);
            AddVanillaArmorSetFamily(sets,
                new[] { "IronHelmet", "AncientIronHelmet" }, new[] { "IronChainmail" },
                new[] { "IronGreaves" }, 350000L);
            AddVanillaArmorSetFamily(sets,
                new[] { "LeadHelmet" }, new[] { "LeadChainmail" },
                new[] { "LeadGreaves" }, 350000L);
            AddVanillaArmorSetFamily(sets,
                new[] { "SilverHelmet" }, new[] { "SilverChainmail" },
                new[] { "SilverGreaves" }, 400000L);
            AddVanillaArmorSetFamily(sets,
                new[] { "TungstenHelmet" }, new[] { "TungstenChainmail" },
                new[] { "TungstenGreaves" }, 400000L);
            AddVanillaArmorSetFamily(sets,
                new[] { "GoldHelmet", "AncientGoldHelmet" }, new[] { "GoldChainmail" },
                new[] { "GoldGreaves" }, 450000L);
            AddVanillaArmorSetFamily(sets,
                new[] { "PlatinumHelmet" }, new[] { "PlatinumChainmail" },
                new[] { "PlatinumGreaves" }, 450000L);

            // Other pre-Hardmode defensive sets.
            AddVanillaArmorSetFamily(sets,
                new[] { "CactusHelmet" }, new[] { "CactusBreastplate" },
                new[] { "CactusLeggings" }, 350000L);
            AddVanillaArmorSetFamily(sets,
                new[] { "PumpkinHelmet" }, new[] { "PumpkinBreastplate" },
                new[] { "PumpkinLeggings" }, 350000L);
            AddVanillaArmorSetFamily(sets,
                new[] { "FossilHelm" }, new[] { "FossilShirt" },
                new[] { "FossilPants" }, 500000L);
            AddVanillaArmorSetFamily(sets,
                new[] { "NinjaHood" }, new[] { "NinjaShirt" },
                new[] { "NinjaPants" }, 500000L);
            AddVanillaArmorSetFamily(sets,
                new[] { "GladiatorHelmet" }, new[] { "GladiatorBreastplate" },
                new[] { "GladiatorLeggings" }, 700000L);

            // Ancient Cobalt is a complete alternate armor family. Ancient
            // Necro headgear is interchangeable with the standard Necro set.
            AddVanillaArmorSetFamily(sets,
                new[] { "AncientCobaltHelmet" },
                new[] { "AncientCobaltBreastplate" },
                new[] { "AncientCobaltLeggings" }, 550000L);
            AddVanillaArmorSetFamily(sets,
                new[] { "NecroHelmet", "AncientNecroHelmet" },
                new[] { "NecroBreastplate" },
                new[] { "NecroGreaves" }, 500000L);

            // Hallowed armor has normal and Ancient variants of each piece.
            AddVanillaArmorSetFamily(sets,
                new[]
                {
                    "HallowedMask", "HallowedHelmet", "HallowedHeadgear", "HallowedHood",
                    "AncientHallowedMask", "AncientHallowedHelmet",
                    "AncientHallowedHeadgear", "AncientHallowedHood"
                },
                new[] { "HallowedPlateMail", "AncientHallowedPlateMail" },
                new[] { "HallowedGreaves", "AncientHallowedGreaves" }, 850000L);

            // Old One's Army base and upgraded armor tiers are distinct sets.
            // Keep each tier exact; mixing an Alt piece into a base set would
            // incorrectly award a set bonus that Terraria does not grant.
            AddVanillaArmorSetFamily(sets,
                new[] { "ApprenticeHat" }, new[] { "ApprenticeRobe" },
                new[] { "ApprenticeTrousers" }, 300000L);
            AddVanillaArmorSetFamily(sets,
                new[] { "ApprenticeAltHead" }, new[] { "ApprenticeAltShirt" },
                new[] { "ApprenticeAltPants" }, 300000L);
            AddVanillaArmorSetFamily(sets,
                new[] { "HuntressWig" }, new[] { "HuntressJerkin" },
                new[] { "HuntressPants" }, 250000L);
            AddVanillaArmorSetFamily(sets,
                new[] { "HuntressAltHead" }, new[] { "HuntressAltShirt" },
                new[] { "HuntressAltPants" }, 250000L);
            AddVanillaArmorSetFamily(sets,
                new[] { "MonkBrows" }, new[] { "MonkShirt" },
                new[] { "MonkPants" }, 300000L);
            AddVanillaArmorSetFamily(sets,
                new[] { "MonkAltHead" }, new[] { "MonkAltShirt" },
                new[] { "MonkAltPants" }, 300000L);
            AddVanillaArmorSetFamily(sets,
                new[] { "SquireGreatHelm" }, new[] { "SquirePlating" },
                new[] { "SquireGreaves" }, 300000L);
            AddVanillaArmorSetFamily(sets,
                new[] { "SquireAltHead" }, new[] { "SquireAltShirt" },
                new[] { "SquireAltPants" }, 900000L);

            return sets.ToArray();
        }

        private static void AddVanillaArmorSetFamily(
            List<(int Head, int Body, int Legs, long BonusScore)> sets,
            string[] headNames, string[] bodyNames, string[] legNames, long bonusScore)
        {
            foreach (string headName in headNames)
            {
                int headType = GetVanillaItemType(headName);
                if (headType <= ItemID.None)
                    continue;

                foreach (string bodyName in bodyNames)
                {
                    int bodyType = GetVanillaItemType(bodyName);
                    if (bodyType <= ItemID.None)
                        continue;

                    foreach (string legName in legNames)
                    {
                        int legType = GetVanillaItemType(legName);
                        if (legType <= ItemID.None)
                            continue;

                        sets.Add((headType, bodyType, legType, bonusScore));
                    }
                }
            }
        }

        private static int GetVanillaItemType(string itemIdFieldName)
        {
            if (string.IsNullOrEmpty(itemIdFieldName))
                return ItemID.None;

            var field = typeof(ItemID).GetField(
                itemIdFieldName,
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            if (field == null || !field.IsLiteral)
                return ItemID.None;

            try
            {
                return Convert.ToInt32(field.GetRawConstantValue());
            }
            catch
            {
                return ItemID.None;
            }
        }

        /// <summary>
        /// Returns a partial set-completion value for a candidate armor piece.
        /// The candidate counts as the next acquired piece; matching pieces already
        /// equipped or held in the agent inventory increase its value. A set is
        /// considered for assembly only when at least one other piece is already owned.
        /// </summary>
        public long GetArmorSetAssemblyPotentialScore(
            int equipmentSlot, int candidateItemType, out int piecesOwnedAfterCandidate)
        {
            piecesOwnedAfterCandidate = 0;
            if (equipmentSlot < 0 || equipmentSlot > 2 ||
                candidateItemType <= ItemID.None || candidateItemType >= ItemLoader.ItemCount)
                return 0L;

            long bestPotential = 0L;
            foreach (var set in VanillaArmorSetBonuses)
            {
                int expectedCandidate = equipmentSlot == 0 ? set.Head :
                    equipmentSlot == 1 ? set.Body : set.Legs;
                if (expectedCandidate != candidateItemType)
                    continue;

                int ownedPieces = 1;
                int equippedOtherPieces = 0;
                if (equipmentSlot != 0)
                {
                    if (OwnsArmorPiece(0, set.Head))
                        ownedPieces++;
                    if (_equipment[0].ItemType == set.Head)
                        equippedOtherPieces++;
                }
                if (equipmentSlot != 1)
                {
                    if (OwnsArmorPiece(1, set.Body))
                        ownedPieces++;
                    if (_equipment[1].ItemType == set.Body)
                        equippedOtherPieces++;
                }
                if (equipmentSlot != 2)
                {
                    if (OwnsArmorPiece(2, set.Legs))
                        ownedPieces++;
                    if (_equipment[2].ItemType == set.Legs)
                        equippedOtherPieces++;
                }

                // When both companion pieces are already equipped, the full-set
                // bonus is present in GetArmorBuildUpgradeScore. Do not count it twice.
                if (equippedOtherPieces >= 2)
                    continue;

                // A lone candidate does not justify pursuing a complete set.
                if (ownedPieces < 2)
                    continue;

                long potential = set.BonusScore * ownedPieces / 3L;
                if (potential > bestPotential)
                {
                    bestPotential = potential;
                    piecesOwnedAfterCandidate = ownedPieces;
                }
            }

            return bestPotential;
        }

        private bool OwnsArmorPiece(int equipmentSlot, int itemType)
        {
            if (equipmentSlot < 0 || equipmentSlot > 2 || itemType <= ItemID.None)
                return false;

            return _equipment[equipmentSlot].ItemType == itemType ||
                CountItem(itemType) > 0;
        }

        public long GetArmorBuildUpgradeScore(int equipmentSlot, int candidateItemType)
        {
            if (equipmentSlot < 0 || equipmentSlot > 2 ||
                candidateItemType < ItemID.None || candidateItemType >= ItemLoader.ItemCount)
                return 0;

            long currentScore = GetArmorBuildScore(-1, ItemID.None);
            long candidateScore = GetArmorBuildScore(equipmentSlot, candidateItemType);
            return candidateScore - currentScore;
        }

        public static bool ValidateVanillaArmorSetCatalog(out string diagnostic)
        {
            if (VanillaArmorSetBonuses == null || VanillaArmorSetBonuses.Length == 0)
            {
                diagnostic = "The vanilla armor-set registry is empty.";
                return false;
            }

            for (int i = 0; i < VanillaArmorSetBonuses.Length; i++)
            {
                var set = VanillaArmorSetBonuses[i];
                if (set.Head <= ItemID.None || set.Body <= ItemID.None || set.Legs <= ItemID.None ||
                    set.Head >= ItemLoader.ItemCount || set.Body >= ItemLoader.ItemCount ||
                    set.Legs >= ItemLoader.ItemCount || set.BonusScore <= 0)
                {
                    diagnostic = "Invalid vanilla armor-set registry entry at index " + i + ".";
                    return false;
                }

                Item head = ContentSamples.ItemsByType[set.Head];
                Item body = ContentSamples.ItemsByType[set.Body];
                Item legs = ContentSamples.ItemsByType[set.Legs];
                if (head == null || head.IsAir || head.headSlot < 0 ||
                    body == null || body.IsAir || body.bodySlot < 0 ||
                    legs == null || legs.IsAir || legs.legSlot < 0)
                {
                    diagnostic = "Vanilla armor-set entry " + i +
                        " no longer resolves to head/body/leg slots in the live content catalog.";
                    return false;
                }

                for (int previous = 0; previous < i; previous++)
                {
                    var earlier = VanillaArmorSetBonuses[previous];
                    if (earlier.Head == set.Head && earlier.Body == set.Body && earlier.Legs == set.Legs)
                    {
                        diagnostic = "Duplicate vanilla armor-set entry at index " + i + ".";
                        return false;
                    }
                }
            }

            diagnostic = "Validated " + VanillaArmorSetBonuses.Length +
                " vanilla defensive armor-set variants against the live content catalog.";
            return true;
        }

        public static bool HasCompleteArmorSetBonus(int headType, int bodyType, int legType)
        {
            if (headType <= ItemID.None || bodyType <= ItemID.None || legType <= ItemID.None ||
                headType >= ItemLoader.ItemCount || bodyType >= ItemLoader.ItemCount ||
                legType >= ItemLoader.ItemCount)
                return false;

            foreach (var set in VanillaArmorSetBonuses)
            {
                if (headType == set.Head && bodyType == set.Body && legType == set.Legs)
                    return true;
            }

            Item headItem = ContentSamples.ItemsByType[headType];
            Item bodyItem = ContentSamples.ItemsByType[bodyType];
            Item legsItem = ContentSamples.ItemsByType[legType];
            if (headItem == null || bodyItem == null || legsItem == null)
                return false;

            if ((headItem.ModItem != null && headItem.ModItem.IsArmorSet(headItem, bodyItem, legsItem)) ||
                (bodyItem.ModItem != null && bodyItem.ModItem.IsArmorSet(headItem, bodyItem, legsItem)) ||
                (legsItem.ModItem != null && legsItem.ModItem.IsArmorSet(headItem, bodyItem, legsItem)))
                return true;

            foreach (GlobalItem globalItem in ModContent.GetContent<GlobalItem>())
            {
                if (!string.IsNullOrEmpty(globalItem.IsArmorSet(headItem, bodyItem, legsItem)))
                    return true;
            }

            return false;
        }

        private static long GetVanillaArmorSetBonusScore(
            int headType, int bodyType, int legType)
        {
            foreach (var set in VanillaArmorSetBonuses)
            {
                if (headType == set.Head && bodyType == set.Body && legType == set.Legs)
                    return set.BonusScore;
            }

            return 0L;
        }

        private long GetArmorBuildScore(int overriddenSlot, int replacementItemType)
        {
            int headType = overriddenSlot == 0 ? replacementItemType : _equipment[0].ItemType;
            int bodyType = overriddenSlot == 1 ? replacementItemType : _equipment[1].ItemType;
            int legType = overriddenSlot == 2 ? replacementItemType : _equipment[2].ItemType;

            long score = GetEquipmentScore(headType, 0) +
                GetEquipmentScore(bodyType, 1) +
                GetEquipmentScore(legType, 2);

            long vanillaSetBonusScore =
                GetVanillaArmorSetBonusScore(headType, bodyType, legType);
            if (vanillaSetBonusScore > 0)
                score += vanillaSetBonusScore;
            else if (HasCompleteArmorSetBonus(headType, bodyType, legType))
                score += 500000L;

            return score;
        }

        private static long GetEquipmentScore(int itemType, int equipmentSlot)
        {
            if (itemType <= ItemID.None || itemType >= ItemLoader.ItemCount)
                return 0;

            Item item = ContentSamples.ItemsByType[itemType];
            if (item == null)
                return 0;

            long rarity = Math.Max(0, item.rare);
            if (equipmentSlot == 0 || equipmentSlot == 1 || equipmentSlot == 2)
                return item.defense * 100000L + rarity * 1000L;
            if (equipmentSlot >= 3 && equipmentSlot <= 9)
                return rarity * 100000L + item.defense * 10000L + item.damage * 100L + item.value;
            if (equipmentSlot == 10)
                return item.damage * 100000L + rarity * 1000L + item.value;
            if (equipmentSlot == 11)
                return item.pick * 100000L + item.axe * 50000L + item.hammer * 25000L + rarity * 1000L + item.value;
            return 0;
        }

        public void UpdateSurvivalTimers()
        {
            if (_healingPotionCooldown > 0)
                _healingPotionCooldown--;
        }

        public bool TryUseBestHealingPotion()
        {
            if (_healingPotionCooldown > 0 || Life <= 0 || Life >= EffectiveMaxLife * 0.65f)
                return false;

            int[] potions =
            {
                ItemID.SuperHealingPotion,
                ItemID.GreaterHealingPotion,
                ItemID.HealingPotion,
                ItemID.LesserHealingPotion
            };

            int selectedType = ItemID.None;
            int selectedHeal = 0;
            foreach (int potionType in potions)
            {
                if (CountItem(potionType) <= 0)
                    continue;

                Item sample = ContentSamples.ItemsByType[potionType];
                int heal = sample == null ? 0 : sample.healLife;
                if (heal > selectedHeal)
                {
                    selectedType = potionType;
                    selectedHeal = heal;
                }
            }

            if (selectedType <= ItemID.None || selectedHeal <= 0 || RemoveItem(selectedType, 1) != 1)
                return false;

            Life = Math.Min(EffectiveMaxLife, Life + selectedHeal);
            _healingPotionCooldown = 3600;
            return true;
        }

        public void RecordDamage(int amount)
        {
            if (amount > 0)
                Life = Math.Max(0, Life - amount);
        }

        public bool HasSearchedChest(int tileX, int tileY)
        {
            return _searchedChestKeys.Contains(GetChestKey(tileX, tileY));
        }

        public void RecordSearchedChest(int tileX, int tileY)
        {
            if (tileX >= 0 && tileY >= 0)
                _searchedChestKeys.Add(GetChestKey(tileX, tileY));
        }

        private static int GetChestKey(int tileX, int tileY)
        {
            return ((tileY & 0xFFFF) << 16) | (tileX & 0xFFFF);
        }

        private bool IsWeaponAvailable(Item item)
        {
            if (item == null || item.damage <= 0 || item.consumable || item.ammo > 0)
                return false;
            if (item.useAmmo > 0 && !HasAmmoFor(item.useAmmo))
                return false;
            return item.mana <= Math.Max(0, Mana);
        }

        public bool CanUseWeaponItemType(int itemType)
        {
            if (itemType <= ItemID.None || itemType >= ItemLoader.ItemCount)
                return false;
            return IsWeaponAvailable(ContentSamples.ItemsByType[itemType]);
        }

        public static AgentCombatClass GetCombatClassForWeapon(Item item)
        {
            if (item == null || item.damage <= 0)
                return AgentCombatClass.Adaptive;

            // Vanilla shortswords use MeleeNoSpeed: they are still melee weapons,
            // but deliberately do not inherit melee attack-speed bonuses.
            if (item.DamageType == DamageClass.Melee ||
                item.DamageType == DamageClass.MeleeNoSpeed)
                return AgentCombatClass.Melee;
            if (item.DamageType == DamageClass.Ranged)
                return AgentCombatClass.Ranged;
            if (item.DamageType == DamageClass.Magic)
                return AgentCombatClass.Magic;
            if (item.DamageType == DamageClass.Summon)
                return AgentCombatClass.Summon;
            return AgentCombatClass.Adaptive;
        }

        private static long GetWeaponBaseScore(Item item)
        {
            if (item == null || item.damage <= 0 || item.consumable || item.ammo > 0)
                return 0;

            // Compare approximate damage output per attack interval rather than
            // raw tooltip damage. Slow weapons should not automatically win over
            // faster alternatives with better sustained output.
            int cadence = item.useTime > 0
                ? item.useTime
                : item.useAnimation > 0 ? item.useAnimation : 30;
            return (long)item.damage * 100000L / cadence +
                Math.Max(0, item.rare) * 25L;
        }

        public static long GetWeaponLoadoutScoreForItem(
            int itemType, AgentCombatClass preferredCombatClass)
        {
            if (itemType <= ItemID.None || itemType >= ItemLoader.ItemCount)
                return 0;

            Item sample = ContentSamples.ItemsByType[itemType];
            long score = GetWeaponBaseScore(sample);
            if (score <= 0)
                return 0;

            AgentCombatClass itemClass = GetCombatClassForWeapon(sample);
            if (preferredCombatClass != AgentCombatClass.Adaptive &&
                itemClass == preferredCombatClass)
                score = score * 115L / 100L;

            return score;
        }

        public long GetWeaponLoadoutScore(int itemType)
        {
            return GetWeaponLoadoutScoreForItem(itemType, PreferredCombatClass);
        }

        private AgentCombatClass GetPreferredCombatClass()
        {
            AgentItemStack equipped = _equipment[10];
            if (!equipped.IsEmpty && equipped.ItemType < ItemLoader.ItemCount)
            {
                Item equippedWeapon = ContentSamples.ItemsByType[equipped.ItemType];
                if (IsWeaponAvailable(equippedWeapon))
                {
                    AgentCombatClass equippedClass = GetCombatClassForWeapon(equippedWeapon);
                    if (equippedClass != AgentCombatClass.Adaptive)
                        return equippedClass;
                }
            }

            // Before the first weapon is equipped, establish a stable preference
            // from the strongest weapon the agent can currently use.
            long bestScore = 0;
            AgentCombatClass bestClass = AgentCombatClass.Adaptive;
            for (int slot = 0; slot < _inventory.Length + _equipment.Length; slot++)
            {
                AgentItemStack stack = slot < _inventory.Length
                    ? _inventory[slot]
                    : _equipment[slot - _inventory.Length];

                if (stack.IsEmpty || stack.ItemType >= ItemLoader.ItemCount)
                    continue;

                Item sample = ContentSamples.ItemsByType[stack.ItemType];
                if (!IsWeaponAvailable(sample))
                    continue;

                long score = GetWeaponBaseScore(sample);
                if (score <= bestScore)
                    continue;

                bestScore = score;
                bestClass = GetCombatClassForWeapon(sample);
            }

            return bestClass;
        }

        public int GetBestWeaponItemType(bool preferRanged = false)
        {
            int bestType = ItemID.None;
            long bestScore = 0;
            AgentCombatClass preferredClass = PreferredCombatClass;

            for (int slot = 0; slot < _inventory.Length + _equipment.Length; slot++)
            {
                AgentItemStack stack = slot < _inventory.Length
                    ? _inventory[slot]
                    : _equipment[slot - _inventory.Length];

                if (stack.IsEmpty || stack.ItemType >= ItemLoader.ItemCount)
                    continue;

                Item sample = ContentSamples.ItemsByType[stack.ItemType];
                if (!IsWeaponAvailable(sample))
                    continue;

                long score = GetWeaponLoadoutScoreForItem(stack.ItemType, preferredClass);

                // Preserve the boss planner's ranged preference without allowing a
                // small ranged weapon to dominate every melee weapon by a fixed bonus.
                if (preferRanged && sample.shoot > ProjectileID.None)
                    score = score * 120L / 100L;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestType = stack.ItemType;
                }
            }

            return bestType;
        }

        internal bool TryGetShotAmmo(int weaponType, out int projectileType, out int bonusDamage, out int ammoItem)
        {
            projectileType = ProjectileID.None;
            bonusDamage = 0;
            ammoItem = ItemID.None;
            if (weaponType <= ItemID.None || weaponType >= ItemLoader.ItemCount)
                return false;

            Item weapon = ContentSamples.ItemsByType[weaponType];
            if (weapon == null || weapon.shoot <= ProjectileID.None)
                return false;

            if (weapon.useAmmo <= 0)
            {
                projectileType = weapon.shoot;
                return true;
            }

            for (int slot = 0; slot < _inventory.Length; slot++)
            {
                AgentItemStack stack = _inventory[slot];
                if (stack.IsEmpty || stack.ItemType >= ItemLoader.ItemCount)
                    continue;

                Item ammo = ContentSamples.ItemsByType[stack.ItemType];
                if (ammo == null || ammo.ammo != weapon.useAmmo || ammo.shoot <= ProjectileID.None)
                    continue;

                ammoItem = stack.ItemType;

                projectileType = ammo.shoot;
                bonusDamage = Math.Max(0, ammo.damage);
                return true;
            }

            return false;
        }

        public bool TryConsumeAmmoForWeapon(int weaponType, out int projectileType, out int bonusDamage)
        {
            if (!TryGetShotAmmo(weaponType, out projectileType, out bonusDamage, out int ammoItem)) return false;
            return ammoItem <= ItemID.None || !ContentSamples.ItemsByType[ammoItem].consumable || RemoveItem(ammoItem, 1) == 1;
        }

        private bool HasAmmoFor(int ammoType)
        {
            foreach (AgentItemStack stack in _inventory)
            {
                if (stack.IsEmpty || stack.ItemType >= ItemLoader.ItemCount)
                    continue;
                Item sample = ContentSamples.ItemsByType[stack.ItemType];
                if (sample != null && sample.ammo == ammoType)
                    return true;
            }
            return false;
        }

        public string GetEquipmentSummary()
        {
            var summary = new System.Text.StringBuilder();
            int shown = 0;
            for (int slot = 0; slot < _equipment.Length && shown < 4; slot++)
            {
                AgentItemStack item = _equipment[slot];
                if (item.IsEmpty)
                    continue;

                if (shown > 0)
                    summary.Append(", ");
                summary.Append(Lang.GetItemNameValue(item.ItemType));
                shown++;
            }

            return shown == 0 ? "none" : summary.ToString();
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
                case AgentGoalType.FindStructure:
                    return GoalWorldX >= 0 && GoalWorldY >= 0 ? "Loot nearby chest" : "Find structure";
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
            if (itemType > ItemID.None && itemType < ItemLoader.ItemCount)
            {
                Item sample = ContentSamples.ItemsByType[itemType];
                if (sample != null && sample.pick > 0)
                    return sample.pick;
            }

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
                ["effectiveMaxLife"] = EffectiveMaxLife,
                ["mana"] = Mana,
                ["maxMana"] = MaxMana,
                ["effectiveMaxMana"] = EffectiveMaxMana,
                ["goal"] = (int)CurrentGoal,
                ["goalItem"] = GoalItemType,
                ["goalX"] = GoalWorldX,
                ["goalY"] = GoalWorldY,
                ["stage"] = (int)ProgressionStage,
                ["resourcesCollected"] = ResourcesCollected,
                ["itemsCrafted"] = ItemsCrafted,
                ["healingPotionCooldown"] = _healingPotionCooldown,
                ["searchedChests"] = new List<int>(_searchedChestKeys),
                ["inventory"] = inventory,
                ["equipment"] = equipment,
                ["inventoryItemData"] = SaveItemDataSlots(_inventory),
                ["equipmentItemData"] = SaveItemDataSlots(_equipment),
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

            MaxLife = Math.Max(1, tag.ContainsKey("maxLife") ? tag.GetInt("maxLife") : 100);
            EffectiveMaxLife = Math.Max(MaxLife,
                tag.ContainsKey("effectiveMaxLife") ? tag.GetInt("effectiveMaxLife") : MaxLife);
            Life = Math.Max(1, Math.Min(EffectiveMaxLife,
                tag.ContainsKey("life") ? tag.GetInt("life") : 100));
            MaxMana = Math.Max(0, tag.ContainsKey("maxMana") ? tag.GetInt("maxMana") : 20);
            EffectiveMaxMana = Math.Max(MaxMana,
                tag.ContainsKey("effectiveMaxMana") ? tag.GetInt("effectiveMaxMana") : MaxMana);
            Mana = Math.Max(0, Math.Min(EffectiveMaxMana,
                tag.ContainsKey("mana") ? tag.GetInt("mana") : 20));
            CurrentGoal = (AgentGoalType)ClampEnum(tag.ContainsKey("goal") ? tag.GetInt("goal") : 0, 0, (int)AgentGoalType.Recover);
            GoalItemType = tag.ContainsKey("goalItem") ? Math.Max(0, tag.GetInt("goalItem")) : ItemID.None;
            GoalWorldX = tag.ContainsKey("goalX") ? tag.GetInt("goalX") : -1;
            GoalWorldY = tag.ContainsKey("goalY") ? tag.GetInt("goalY") : -1;
            ProgressionStage = (AgentProgressionStage)ClampEnum(tag.ContainsKey("stage") ? tag.GetInt("stage") : 0, 0, (int)AgentProgressionStage.Endgame);
            ResourcesCollected = Math.Max(0, tag.ContainsKey("resourcesCollected") ? tag.GetInt("resourcesCollected") : 0);
            ItemsCrafted = Math.Max(0, tag.ContainsKey("itemsCrafted") ? tag.GetInt("itemsCrafted") : 0);
            _healingPotionCooldown = Math.Max(0, tag.ContainsKey("healingPotionCooldown") ? tag.GetInt("healingPotionCooldown") : 0);
            LoadIntSet(tag, "searchedChests", _searchedChestKeys);

            Array.Clear(_inventory, 0, _inventory.Length);
            Array.Clear(_equipment, 0, _equipment.Length);
            LoadSlots(tag, "inventory", _inventory);
            LoadSlots(tag, "equipment", _equipment);
            LoadItemDataSlots(tag, "inventoryItemData", _inventory);
            LoadItemDataSlots(tag, "equipmentItemData", _equipment);

            // Save versions before v4 used equipment slots 8/9 for weapon/tool.
            // Version 4 reserves all seven vanilla accessory slots (3-9), so move
            // those two legacy entries to their new dedicated slots 10/11.
            int savedSchema = tag.ContainsKey("schemaVersion") ? tag.GetInt("schemaVersion") : 1;
            if (savedSchema < 4)
            {
                _equipment[10] = _equipment[8];
                _equipment[11] = _equipment[9];
                _equipment[8] = default;
                _equipment[9] = default;
            }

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
                {
                    int itemMaxStack = GetMaximumStackForItem(itemType);
                    if (itemMaxStack > 0)
                        slots[index] = new AgentItemStack(itemType, Math.Min(itemMaxStack, stack), prefix);
                }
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

        private static List<TagCompound> SaveItemDataSlots(AgentItemStack[] slots)
        {
            var values = new List<TagCompound>();
            for (int i = 0; i < slots.Length; i++)
            {
                AgentItemStack stack = slots[i];
                if (stack.IsEmpty || stack.ItemData == null ||
                    !AgentItemStack.CanPreserveItemData(stack.ItemData))
                    continue;

                try
                {
                    Item item = stack.CreateItem();
                    TagCompound itemData = ItemIO.Save(item);
                    if (itemData == null)
                        continue;

                    values.Add(new TagCompound
                    {
                        ["slot"] = i,
                        ["item"] = itemData
                    });
                }
                catch
                {
                    // The compact type/stack/prefix record was already saved.
                    // A broken mod SaveData hook must not abort the agent/world save.
                }
            }
            return values;
        }

        private static void LoadItemDataSlots(
            TagCompound root, string key, AgentItemStack[] slots)
        {
            if (root == null || !root.ContainsKey(key))
                return;

            IList<TagCompound> values;
            try
            {
                values = root.GetList<TagCompound>(key);
            }
            catch
            {
                // A malformed extension list must not invalidate compact slots.
                return;
            }

            foreach (TagCompound saved in values)
            {
                try
                {
                    if (saved == null || !saved.ContainsKey("slot") ||
                        !saved.ContainsKey("item"))
                        continue;

                    int index = saved.GetInt("slot");
                    if (index < 0 || index >= slots.Length || slots[index].IsEmpty)
                        continue;

                    Item item = ItemIO.Load(saved.GetCompound("item"));
                    if (item == null || item.IsAir ||
                        item.type != slots[index].ItemType ||
                        item.prefix != slots[index].Prefix ||
                        !AgentItemStack.CanPreserveItemData(item))
                        continue;

                    item.stack = Math.Min(slots[index].Stack,
                        GetMaximumStackForItem(item.type));
                    slots[index] = new AgentItemStack(item);
                }
                catch
                {
                    // Keep the compact type/stack/prefix record loaded above.
                    // A damaged item payload or missing dependency must not discard the slot.
                }
            }
        }

        public void WriteNetState(BinaryWriter writer)
        {
            writer.Write(Id ?? string.Empty);
            writer.Write(Name ?? string.Empty);
            writer.Write(Life);
            writer.Write(MaxLife);
            writer.Write(EffectiveMaxLife);
            writer.Write(Mana);
            writer.Write(MaxMana);
            writer.Write(EffectiveMaxMana);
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
            writer.Write(_healingPotionCooldown);
            WriteIntSet(writer, _searchedChestKeys);
        }

        public void ReadNetState(BinaryReader reader)
        {
            Id = reader.ReadString();
            Name = reader.ReadString();
            int currentLife = reader.ReadInt32();
            MaxLife = Math.Max(1, reader.ReadInt32());
            EffectiveMaxLife = Math.Max(MaxLife, reader.ReadInt32());
            Life = Math.Max(0, Math.Min(EffectiveMaxLife, currentLife));
            int currentMana = reader.ReadInt32();
            MaxMana = Math.Max(0, reader.ReadInt32());
            EffectiveMaxMana = Math.Max(MaxMana, reader.ReadInt32());
            Mana = Math.Max(0, Math.Min(EffectiveMaxMana, currentMana));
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
            _healingPotionCooldown = Math.Max(0, reader.ReadInt32());
            ReadIntSet(reader, _searchedChestKeys);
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

                bool hasItemData = !item.IsEmpty && item.ItemData != null &&
                    AgentItemStack.CanPreserveItemData(item.ItemData);
                writer.Write(hasItemData);
                if (hasItemData)
                    ItemIO.Send(item.CreateItem(), writer, writeStack: true, writeFavorite: true);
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
                bool hasItemData = reader.ReadBoolean();
                Item itemData = hasItemData
                    ? ItemIO.Receive(reader, readStack: true, readFavorite: true)
                    : null;

                if (itemType > ItemID.None && stack > 0)
                {
                    int itemMaxStack = GetMaximumStackForItem(itemType);
                    if (itemMaxStack > 0)
                    {
                        AgentItemStack restored = new AgentItemStack(
                            itemType, Math.Min(itemMaxStack, stack), prefix);
                        if (itemData != null && !itemData.IsAir &&
                            itemData.type == itemType && itemData.prefix == prefix &&
                            AgentItemStack.CanPreserveItemData(itemData))
                        {
                            itemData.stack = restored.Stack;
                            restored.ItemData = itemData;
                            restored.ItemDataFingerprint =
                                AgentItemStack.CalculateItemDataFingerprint(itemData);
                        }
                        slots[i] = restored;
                    }
                }
            }
        }
    }
}