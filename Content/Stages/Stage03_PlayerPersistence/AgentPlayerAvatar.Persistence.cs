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
    /// <summary>Stage 3 extended Player-state save, load and network serialization.</summary>
    public sealed partial class AgentPlayerAvatar
    {
        private Dictionary<Item, ulong> _extendedItemDataFingerprintCache =
            new Dictionary<Item, ulong>();

        public bool CaptureExtendedPlayerState(bool refreshItemDataFingerprints = false)
        {
            bool refreshFingerprints = refreshItemDataFingerprints ||
                Main.GameUpdateCount % 10UL == 0UL;
            var currentFingerprints = new Dictionary<Item, ulong>();

            int hash = 17;
            hash = AddItemArrayHash(hash, armor, 10, refreshFingerprints, currentFingerprints);
            hash = AddItemArrayHash(hash, dye, 0, refreshFingerprints, currentFingerprints);
            hash = AddItemArrayHash(hash, miscEquips, 0, refreshFingerprints, currentFingerprints);
            hash = AddItemArrayHash(hash, miscDyes, 0, refreshFingerprints, currentFingerprints);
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
                hash = AddItemHash(hash, slot.FunctionalItem, refreshFingerprints, currentFingerprints);
                hash = AddItemHash(hash, slot.VanityItem, refreshFingerprints, currentFingerprints);
                hash = AddItemHash(hash, slot.DyeItem, refreshFingerprints, currentFingerprints);
                hash = unchecked(hash * 31 + (slot.HideVisuals ? 1 : 0));
            }

            _extendedItemDataFingerprintCache = currentFingerprints;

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
            _extendedItemDataFingerprintCache.Clear();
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

            _extendedItemDataFingerprintCache.Clear();
            _hasExtendedStateHash = false;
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
            {
                Item item = items[i] ?? new Item();
                // Store scalar fallback values as invariant decimal strings.
                // TagIO may compact small numeric tags to Int16, while GetInt
                // requires an Int32 tag and is intentionally strict.
                var saved = new TagCompound
                {
                    ["oriaAiItemType"] = item.IsAir ? string.Empty : item.type.ToString(),
                    ["oriaAiItemStack"] = item.IsAir ? string.Empty : item.stack.ToString(),
                    ["oriaAiItemPrefix"] = item.IsAir ? string.Empty : item.prefix.ToString()
                };

                try
                {
                    TagCompound itemData = ItemIO.Save(item);
                    if (itemData != null)
                        saved["oriaAiItemData"] = itemData;
                    else if (!AgentItemStack.CanPreserveItemData(item))
                        throw new InvalidOperationException("ItemIO.Save returned no data for an unsupported item.");
                }
                catch
                {
                    // Preserve a compact identity only for the already-supported
                    // non-combat, non-accessory item-data slice.
                    if (!AgentItemStack.CanPreserveItemData(item))
                        throw;
                }

                values.Add(saved);
            }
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
            {
                TagCompound saved = values[i];
                if (saved == null)
                    continue;

                // New entries wrap ItemIO data and keep a compact identity for
                // supported non-combat items. Raw ItemIO tags remain readable
                // for worlds saved by earlier versions.
                if (!saved.ContainsKey("oriaAiItemType"))
                {
                    target[start + i] = ItemIO.Load(saved);
                    continue;
                }

                int.TryParse(saved.GetString("oriaAiItemType"), out int savedType);
                int.TryParse(saved.GetString("oriaAiItemStack"), out int savedStack);
                int.TryParse(saved.GetString("oriaAiItemPrefix"), out int savedPrefix);
                Item loaded = null;

                if (saved.ContainsKey("oriaAiItemData"))
                {
                    try
                    {
                        loaded = ItemIO.Load(saved.GetCompound("oriaAiItemData"));
                    }
                    catch
                    {
                        Item fallback = CreateSafeExtendedItemFallback(
                            savedType, savedStack, savedPrefix);
                        if (fallback == null)
                            throw;

                        loaded = fallback;
                    }
                }

                bool identityMatches = loaded != null && !loaded.IsAir &&
                    loaded.type == savedType && loaded.stack == savedStack &&
                    loaded.prefix == savedPrefix;

                if (!identityMatches)
                {
                    // Never trust a successfully deserialized payload whose
                    // identity differs from the compact record.
                    loaded = CreateSafeExtendedItemFallback(
                        savedType, savedStack, savedPrefix);
                }

                target[start + i] = loaded ?? new Item();
            }
        }


        private static Item CreateSafeExtendedItemFallback(int itemType, int stack, int prefix)
        {
            if (itemType <= ItemID.None || itemType >= ItemLoader.ItemCount || stack <= 0)
                return null;

            Item fallback = new Item(itemType, stack, prefix);
            return AgentItemStack.CanPreserveItemData(fallback) ? fallback : null;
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


        private int AddItemArrayHash(
            int hash, Item[] items, int startIndex, bool refreshItemDataFingerprints,
            Dictionary<Item, ulong> currentFingerprints)
        {
            for (int i = Math.Max(0, startIndex); i < items.Length; i++)
                hash = AddItemHash(hash, items[i], refreshItemDataFingerprints, currentFingerprints);
            return hash;
        }


        private int AddItemHash(
            int hash, Item item, bool refreshItemDataFingerprints,
            Dictionary<Item, ulong> currentFingerprints)
        {
            if (item == null || item.IsAir)
                return unchecked(hash * 31);

            hash = unchecked(hash * 31 + item.type);
            hash = unchecked(hash * 31 + item.stack);
            hash = unchecked(hash * 31 + item.prefix);

            // ItemIO fingerprints are restricted by AgentItemStack to supported
            // non-combat, non-accessory items with per-entity mod state.
            if (!AgentItemStack.CanPreserveItemData(item))
                return hash;

            ulong fingerprint;
            if (!refreshItemDataFingerprints &&
                _extendedItemDataFingerprintCache.TryGetValue(item, out fingerprint))
            {
                // Reuse the last serialized fingerprint between periodic refreshes.
            }
            else
            {
                fingerprint = AgentItemStack.CalculateItemDataFingerprint(item);
            }

            currentFingerprints[item] = fingerprint;
            hash = unchecked(hash * 31 + (int)fingerprint);
            hash = unchecked(hash * 31 + (int)(fingerprint >> 32));
            return hash;
        }


        private static int AddBoolArrayHash(int hash, bool[] values)
        {
            foreach (bool value in values)
                hash = unchecked(hash * 31 + (value ? 1 : 0));
            return hash;
        }


    }
}
