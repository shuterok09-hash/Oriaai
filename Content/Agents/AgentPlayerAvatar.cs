using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.Default;
using Terraria.ModLoader.IO;

namespace OriaAI.Content.Agents
{
    /// <summary>
    /// A native Terraria Player instance owned by OriaAI. Its autonomous
    /// decisions live in AgentBrain; it is not backed by a ModNPC entity.
    /// </summary>
    public sealed class AgentPlayerAvatar : Player
    {
        private string _appearanceId = string.Empty;

        public AgentBrain Brain { get; }

        public AgentPlayerAvatar() : base()
        {
            Brain = new AgentBrain(this);
            active = false;
            dead = false;
            ghost = false;
            hostile = false;
            team = 0;
            name = "OriaAI";
            Male = true;
            isDisplayDollOrInanimate = false;
            width = 20;
            height = 42;
        }

        public void InitializeCharacter(string agentName, Vector2 spawnPosition, int direction = 1)
        {
            Brain.SetInitialDirection(direction);
            Brain.InitializeCharacter(agentName, spawnPosition);
            SynchronizeCharacter(Brain.Character);
        }

        public void SynchronizeCharacter(AgentCharacter character)
        {
            if (character == null)
                return;

            if (!string.Equals(_appearanceId, character.Id, StringComparison.Ordinal))
                ApplyStableAppearance(character.Id);

            name = string.IsNullOrWhiteSpace(character.Name) ? "Explorer" : character.Name;
            active = !Brain.IsKnockedOut;
            dead = false;
            ghost = false;
            hostile = false;
            team = 0;
            gravDir = 1f;
            lavaImmune = false;

            statLifeMax = Math.Max(1, character.MaxLife);
            statManaMax = Math.Max(0, character.MaxMana);
            if (!Brain.IsKnockedOut)
            {
                statLife = Math.Max(1, Math.Min(character.EffectiveMaxLife, character.Life));
                statMana = Math.Max(0, Math.Min(character.EffectiveMaxMana, character.Mana));
            }

            SynchronizeInventory(character);
            SynchronizeVisibleEquipment(character);
        }

        public void SetAgentControls(
            Vector2 movementIntent,
            bool jumpRequested,
            bool downRequested = false,
            bool upRequested = false,
            bool useItemRequested = false)
        {
            controlLeft = movementIntent.X < -0.05f;
            controlRight = movementIntent.X > 0.05f;
            controlJump = jumpRequested;
            controlDown = downRequested;
            controlUp = upRequested;
            controlUseItem = useItemRequested;
        }

        /// <summary>
        /// Copies runtime Player inventory and functional equipment changes back
        /// into the durable per-agent character model after Player.Update.
        /// </summary>
        public bool CaptureCharacterState(AgentCharacter character)
        {
            if (character == null)
                return false;

            bool changed = false;
            int inventorySlots = Math.Min(AgentCharacter.InventorySlotCount, inventory.Length);
            for (int slot = 0; slot < inventorySlots; slot++)
            {
                Item item = inventory[slot];
                changed |= character.SetInventorySlot(
                    slot,
                    item == null || item.IsAir ? ItemID.None : item.type,
                    item == null || item.IsAir ? 0 : item.stack,
                    item == null || item.IsAir ? (byte)0 : (byte)item.prefix);
            }

            int equipmentSlots = Math.Min(10, Math.Min(AgentCharacter.EquipmentSlotCount, armor.Length));
            for (int slot = 0; slot < equipmentSlots; slot++)
            {
                Item item = armor[slot];
                changed |= character.SetEquipmentSlot(
                    slot,
                    item == null || item.IsAir ? ItemID.None : item.type,
                    item == null || item.IsAir ? 0 : item.stack,
                    item == null || item.IsAir ? (byte)0 : (byte)item.prefix);
            }

            return changed;
        }


        private bool _hasExtendedStateHash;
        private int _lastExtendedStateHash;

        /// <summary>
        /// Tracks the extended vanilla and modded Player state so server snapshots
        /// are sent when vanity, dyes, immunities, cooldowns or extra slots change.
        /// </summary>
        public bool CaptureExtendedPlayerState()
        {
            int hash = 17;
            hash = AddItemArrayHash(hash, armor, 10);
            hash = AddItemArrayHash(hash, dye, 0);
            hash = AddItemArrayHash(hash, miscEquips, 0);
            hash = AddItemArrayHash(hash, miscDyes, 0);
            hash = AddBoolArrayHash(hash, hideVisibleAccessory);
            hash = AddBoolArrayHash(hash, buffImmune);
            hash = unchecked(hash * 31 + (immune ? 1 : 0));
            hash = unchecked(hash * 31 + immuneTime);
            hash = unchecked(hash * 31 + potionDelay);
            hash = unchecked(hash * 31 + manaRegenDelay.GetHashCode());

            for (int i = 0; i < hurtCooldowns.Length; i++)
                hash = unchecked(hash * 31 + hurtCooldowns[i]);

            ModAccessorySlotPlayer slotPlayer = GetModPlayer<ModAccessorySlotPlayer>();
            AccessorySlotLoader slotLoader = LoaderManager.Get<AccessorySlotLoader>();
            for (int i = 0; i < slotPlayer.SlotCount; i++)
            {
                ModAccessorySlot slot = slotLoader.Get(i, this);
                if (slot == null)
                    continue;

                hash = unchecked(hash * 31 + (slot.FullName ?? string.Empty).GetHashCode());
                hash = AddItemHash(hash, slot.FunctionalItem);
                hash = AddItemHash(hash, slot.VanityItem);
                hash = AddItemHash(hash, slot.DyeItem);
                hash = unchecked(hash * 31 + (slot.HideVisuals ? 1 : 0));
            }

            bool changed = !_hasExtendedStateHash || hash != _lastExtendedStateHash;
            _hasExtendedStateHash = true;
            _lastExtendedStateHash = hash;
            return changed;
        }

        public void SaveExtendedPlayerState(TagCompound root)
        {
            if (root == null)
                return;

            var state = new TagCompound
            {
                // Player.armor[0..9] is already represented by AgentCharacter.
                // Keep all social/vanity armor and accessory items independently.
                ["vanityArmor"] = SaveItemArray(armor, 10),
                ["dyes"] = SaveItemArray(dye, 0),
                ["miscEquips"] = SaveItemArray(miscEquips, 0),
                ["miscDyes"] = SaveItemArray(miscDyes, 0),
                ["hiddenAccessories"] = SaveEnabledFlags(hideVisibleAccessory),
                ["buffImmunities"] = SaveEnabledFlags(buffImmune),
                ["immune"] = immune,
                ["immuneTime"] = Math.Max(0, immuneTime),
                ["hurtCooldowns"] = new List<int>(hurtCooldowns),
                ["potionDelay"] = Math.Max(0, potionDelay),
                ["manaRegenDelay"] = Math.Max(0f, manaRegenDelay),
                ["moddedAccessorySlots"] = SaveModdedAccessorySlots()
            };

            root["playerExtendedState"] = state;
        }

        public void LoadExtendedPlayerState(TagCompound root)
        {
            if (root == null || !root.ContainsKey("playerExtendedState"))
                return;

            TagCompound state = root.GetCompound("playerExtendedState");
            LoadItemArray(state, "vanityArmor", armor, 10);
            LoadItemArray(state, "dyes", dye, 0);
            LoadItemArray(state, "miscEquips", miscEquips, 0);
            LoadItemArray(state, "miscDyes", miscDyes, 0);
            LoadEnabledFlags(state, "hiddenAccessories", hideVisibleAccessory);
            LoadEnabledFlags(state, "buffImmunities", buffImmune);

            immune = state.ContainsKey("immune") && state.GetBool("immune");
            immuneTime = Math.Max(0, state.ContainsKey("immuneTime") ? state.GetInt("immuneTime") : 0);
            potionDelay = Math.Max(0, state.ContainsKey("potionDelay") ? state.GetInt("potionDelay") : 0);
            manaRegenDelay = Math.Max(0f, state.ContainsKey("manaRegenDelay") ? state.GetFloat("manaRegenDelay") : 0f);

            Array.Clear(hurtCooldowns, 0, hurtCooldowns.Length);
            if (state.ContainsKey("hurtCooldowns"))
            {
                IList<int> values = state.GetList<int>("hurtCooldowns");
                for (int i = 0; i < values.Count && i < hurtCooldowns.Length; i++)
                    hurtCooldowns[i] = Math.Max(0, values[i]);
            }

            LoadModdedAccessorySlots(state);
            _hasExtendedStateHash = false;
        }

        public void WriteExtendedPlayerNetState(BinaryWriter writer)
        {
            WriteItemArray(writer, armor, 10);
            WriteItemArray(writer, dye, 0);
            WriteItemArray(writer, miscEquips, 0);
            WriteItemArray(writer, miscDyes, 0);
            WriteBoolArray(writer, hideVisibleAccessory);
            WriteBoolArray(writer, buffImmune);
            writer.Write(immune);
            writer.Write(immuneTime);
            writer.Write(potionDelay);
            writer.Write(manaRegenDelay);
            writer.Write(hurtCooldowns.Length);
            foreach (int cooldown in hurtCooldowns)
                writer.Write(cooldown);

            ModAccessorySlotPlayer slotPlayer = GetModPlayer<ModAccessorySlotPlayer>();
            AccessorySlotLoader slotLoader = LoaderManager.Get<AccessorySlotLoader>();
            writer.Write(slotPlayer.LoadedSlotCount);
            for (int i = 0; i < slotPlayer.LoadedSlotCount; i++)
            {
                ModAccessorySlot slot = slotLoader.Get(i, this);
                writer.Write(slot?.FullName ?? string.Empty);
                ItemIO.Send(slot?.FunctionalItem ?? new Item(), writer, writeStack: true, writeFavorite: true);
                ItemIO.Send(slot?.VanityItem ?? new Item(), writer, writeStack: true, writeFavorite: true);
                ItemIO.Send(slot?.DyeItem ?? new Item(), writer, writeStack: true, writeFavorite: true);
                writer.Write(slot != null && slot.HideVisuals);
            }
        }

        public void ReadExtendedPlayerNetState(BinaryReader reader)
        {
            ReadItemArray(reader, armor, 10);
            ReadItemArray(reader, dye, 0);
            ReadItemArray(reader, miscEquips, 0);
            ReadItemArray(reader, miscDyes, 0);
            ReadBoolArray(reader, hideVisibleAccessory);
            ReadBoolArray(reader, buffImmune);
            immune = reader.ReadBoolean();
            immuneTime = Math.Max(0, reader.ReadInt32());
            potionDelay = Math.Max(0, reader.ReadInt32());
            manaRegenDelay = Math.Max(0f, reader.ReadSingle());

            int cooldownCount = Math.Max(0, Math.Min(reader.ReadInt32(), 64));
            for (int i = 0; i < cooldownCount; i++)
            {
                int cooldown = Math.Max(0, reader.ReadInt32());
                if (i < hurtCooldowns.Length)
                    hurtCooldowns[i] = cooldown;
            }
            for (int i = cooldownCount; i < hurtCooldowns.Length; i++)
                hurtCooldowns[i] = 0;

            int slotCount = Math.Max(0, Math.Min(reader.ReadInt32(), 256));
            ModAccessorySlotPlayer slotPlayer = GetModPlayer<ModAccessorySlotPlayer>();
            AccessorySlotLoader slotLoader = LoaderManager.Get<AccessorySlotLoader>();
            for (int i = 0; i < slotCount; i++)
            {
                string fullName = reader.ReadString();
                Item functional = ItemIO.Receive(reader, readStack: true, readFavorite: true);
                Item vanity = ItemIO.Receive(reader, readStack: true, readFavorite: true);
                Item dyeItem = ItemIO.Receive(reader, readStack: true, readFavorite: true);
                bool hideVisuals = reader.ReadBoolean();

                ModAccessorySlot target = null;
                for (int slotIndex = 0; slotIndex < slotPlayer.LoadedSlotCount; slotIndex++)
                {
                    ModAccessorySlot candidate = slotLoader.Get(slotIndex, this);
                    if (candidate != null && string.Equals(candidate.FullName, fullName, StringComparison.Ordinal))
                    {
                        target = candidate;
                        break;
                    }
                }

                if (target != null)
                {
                    target.FunctionalItem = functional;
                    target.VanityItem = vanity;
                    target.DyeItem = dyeItem;
                    target.HideVisuals = hideVisuals;
                }
            }

            _hasExtendedStateHash = false;
        }

        private List<TagCompound> SaveModdedAccessorySlots()
        {
            var values = new List<TagCompound>();
            ModAccessorySlotPlayer slotPlayer = GetModPlayer<ModAccessorySlotPlayer>();
            AccessorySlotLoader slotLoader = LoaderManager.Get<AccessorySlotLoader>();

            // SlotCount includes unloaded slots so their stored contents can survive
            // a mod being disabled and then re-enabled.
            for (int i = 0; i < slotPlayer.SlotCount; i++)
            {
                ModAccessorySlot slot = slotLoader.Get(i, this);
                if (slot == null)
                    continue;

                values.Add(new TagCompound
                {
                    ["fullName"] = slot.FullName ?? string.Empty,
                    ["functional"] = ItemIO.Save(slot.FunctionalItem ?? new Item()),
                    ["vanity"] = ItemIO.Save(slot.VanityItem ?? new Item()),
                    ["dye"] = ItemIO.Save(slot.DyeItem ?? new Item()),
                    ["hideVisuals"] = slot.HideVisuals
                });
            }

            return values;
        }

        private void LoadModdedAccessorySlots(TagCompound state)
        {
            if (!state.ContainsKey("moddedAccessorySlots"))
                return;

            IList<TagCompound> values = state.GetList<TagCompound>("moddedAccessorySlots");
            ModAccessorySlotPlayer slotPlayer = GetModPlayer<ModAccessorySlotPlayer>();
            AccessorySlotLoader slotLoader = LoaderManager.Get<AccessorySlotLoader>();

            foreach (TagCompound saved in values)
            {
                string fullName = saved.ContainsKey("fullName") ? saved.GetString("fullName") : string.Empty;
                Item functional = saved.ContainsKey("functional") ? ItemIO.Load(saved.GetCompound("functional")) : new Item();
                Item vanity = saved.ContainsKey("vanity") ? ItemIO.Load(saved.GetCompound("vanity")) : new Item();
                Item dyeItem = saved.ContainsKey("dye") ? ItemIO.Load(saved.GetCompound("dye")) : new Item();

                for (int i = 0; i < slotPlayer.SlotCount; i++)
                {
                    ModAccessorySlot slot = slotLoader.Get(i, this);
                    if (slot == null || !string.Equals(slot.FullName, fullName, StringComparison.Ordinal))
                        continue;

                    slot.FunctionalItem = functional;
                    slot.VanityItem = vanity;
                    slot.DyeItem = dyeItem;
                    slot.HideVisuals = saved.ContainsKey("hideVisuals") && saved.GetBool("hideVisuals");
                    break;
                }
            }
        }

        private static List<TagCompound> SaveItemArray(Item[] items, int startIndex)
        {
            var values = new List<TagCompound>();
            for (int i = Math.Max(0, startIndex); i < items.Length; i++)
                values.Add(ItemIO.Save(items[i] ?? new Item()));
            return values;
        }

        private static void LoadItemArray(TagCompound state, string key, Item[] target, int startIndex)
        {
            if (!state.ContainsKey(key))
                return;

            int start = Math.Max(0, startIndex);
            for (int i = start; i < target.Length; i++)
                target[i] = new Item();

            IList<TagCompound> values = state.GetList<TagCompound>(key);
            for (int i = 0; i < values.Count && start + i < target.Length; i++)
                target[start + i] = ItemIO.Load(values[i]);
        }

        private static List<int> SaveEnabledFlags(bool[] flags)
        {
            var values = new List<int>();
            for (int i = 0; i < flags.Length; i++)
                if (flags[i])
                    values.Add(i);
            return values;
        }

        private static void LoadEnabledFlags(TagCompound state, string key, bool[] target)
        {
            Array.Clear(target, 0, target.Length);
            if (!state.ContainsKey(key))
                return;

            IList<int> values = state.GetList<int>(key);
            foreach (int index in values)
                if (index >= 0 && index < target.Length)
                    target[index] = true;
        }

        private static void WriteItemArray(BinaryWriter writer, Item[] items, int startIndex)
        {
            int count = Math.Max(0, items.Length - Math.Max(0, startIndex));
            writer.Write(count);
            for (int i = 0; i < count; i++)
                ItemIO.Send(items[startIndex + i] ?? new Item(), writer, writeStack: true, writeFavorite: true);
        }

        private static void ReadItemArray(BinaryReader reader, Item[] target, int startIndex)
        {
            int count = Math.Max(0, Math.Min(reader.ReadInt32(), 512));
            int start = Math.Max(0, startIndex);
            for (int i = start; i < target.Length; i++)
                target[i] = new Item();

            for (int i = 0; i < count; i++)
            {
                Item item = ItemIO.Receive(reader, readStack: true, readFavorite: true);
                if (start + i < target.Length)
                    target[start + i] = item;
            }
        }

        private static void WriteBoolArray(BinaryWriter writer, bool[] values)
        {
            writer.Write(values.Length);
            foreach (bool value in values)
                writer.Write(value);
        }

        private static void ReadBoolArray(BinaryReader reader, bool[] target)
        {
            int count = Math.Max(0, Math.Min(reader.ReadInt32(), 4096));
            Array.Clear(target, 0, target.Length);
            for (int i = 0; i < count; i++)
            {
                bool value = reader.ReadBoolean();
                if (i < target.Length)
                    target[i] = value;
            }
        }

        private static int AddItemArrayHash(int hash, Item[] items, int startIndex)
        {
            for (int i = Math.Max(0, startIndex); i < items.Length; i++)
                hash = AddItemHash(hash, items[i]);
            return hash;
        }

        private static int AddItemHash(int hash, Item item)
        {
            if (item == null || item.IsAir)
                return unchecked(hash * 31);

            hash = unchecked(hash * 31 + item.type);
            hash = unchecked(hash * 31 + item.stack);
            return unchecked(hash * 31 + item.prefix);
        }

        private static int AddBoolArrayHash(int hash, bool[] values)
        {
            foreach (bool value in values)
                hash = unchecked(hash * 31 + (value ? 1 : 0));
            return hash;
        }

        public TagCompound SaveAgentData() => Brain.Save();

        public void LoadAgentData(TagCompound tag)
        {
            Brain.Load(tag);
            SynchronizeCharacter(Brain.Character);
        }

        public void WriteAgentNetState(BinaryWriter writer)
        {
            writer.Write(Brain.Character.Id ?? string.Empty);
            Brain.WriteNetState(writer);
        }

        public void ReadAgentNetState(BinaryReader reader)
        {
            Brain.ReadNetState(reader);
            SynchronizeCharacter(Brain.Character);
        }

        private void SynchronizeInventory(AgentCharacter character)
        {
            int slotsToCopy = Math.Min(AgentCharacter.InventorySlotCount, inventory.Length);
            for (int slot = 0; slot < slotsToCopy; slot++)
            {
                AgentItemStack stored = character.GetInventorySlot(slot);
                Item current = inventory[slot];

                if (stored.IsEmpty || stored.ItemType <= 0 || stored.ItemType >= ItemLoader.ItemCount)
                {
                    if (current == null)
                        inventory[slot] = new Item();
                    else if (!current.IsAir)
                        current.TurnToAir();
                    continue;
                }

                bool matches = current != null &&
                    !current.IsAir &&
                    current.type == stored.ItemType &&
                    current.stack == stored.Stack &&
                    current.prefix == stored.Prefix;

                if (!matches)
                    inventory[slot] = new Item(stored.ItemType, stored.Stack, stored.Prefix);
            }
        }

        private void SynchronizeVisibleEquipment(AgentCharacter character)
        {
            int slotsToCopy = Math.Min(10, Math.Min(AgentCharacter.EquipmentSlotCount, armor.Length));
            for (int slot = 0; slot < slotsToCopy; slot++)
            {
                AgentItemStack stored = character.GetEquipmentSlot(slot);
                Item current = armor[slot];

                if (stored.IsEmpty || stored.ItemType <= 0 || stored.ItemType >= ItemLoader.ItemCount)
                {
                    if (current == null)
                        armor[slot] = new Item();
                    else if (!current.IsAir)
                        current.TurnToAir();
                    continue;
                }

                bool matches = current != null &&
                    !current.IsAir &&
                    current.type == stored.ItemType &&
                    current.stack == stored.Stack &&
                    current.prefix == stored.Prefix;

                if (!matches)
                    armor[slot] = new Item(stored.ItemType, stored.Stack, stored.Prefix);
            }

            head = armor[0] == null || armor[0].IsAir ? -1 : armor[0].headSlot;
            body = armor[1] == null || armor[1].IsAir ? -1 : armor[1].bodySlot;
            legs = armor[2] == null || armor[2].IsAir ? -1 : armor[2].legSlot;
        }

        private void ApplyStableAppearance(string characterId)
        {
            uint seed = 2166136261;
            if (characterId != null)
            {
                for (int i = 0; i < characterId.Length; i++)
                {
                    seed ^= characterId[i];
                    seed *= 16777619;
                }
            }

            Male = (seed & 1u) == 0u;
            hair = (int)(seed % 54u);
            hairColor = new Color(
                (byte)(40u + seed % 170u),
                (byte)(35u + (seed >> 7) % 150u),
                (byte)(30u + (seed >> 13) % 140u));

            switch ((seed >> 3) % 5u)
            {
                case 0: skinColor = new Color(255, 224, 189); break;
                case 1: skinColor = new Color(231, 190, 145); break;
                case 2: skinColor = new Color(198, 143, 104); break;
                case 3: skinColor = new Color(150, 103, 75); break;
                default: skinColor = new Color(112, 78, 62); break;
            }

            eyeColor = new Color(65, 85, 110);
            shirtColor = new Color(
                (byte)(55u + (seed >> 4) % 150u),
                (byte)(55u + (seed >> 10) % 145u),
                (byte)(65u + (seed >> 16) % 135u));
            underShirtColor = new Color(190, 190, 190);
            pantsColor = new Color(65, 80, 110);
            shoeColor = new Color(90, 75, 65);
            _appearanceId = characterId ?? string.Empty;
        }
    }
}