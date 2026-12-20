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
    public sealed partial class AgentPlayerAvatar : Player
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
            bool refreshItemDataFingerprints = Main.GameUpdateCount % 10UL == 0UL;
            int inventorySlots = Math.Min(AgentCharacter.InventorySlotCount, inventory.Length);
            for (int slot = 0; slot < inventorySlots; slot++)
            {
                Item item = inventory[slot];
                changed |= character.SetInventorySlot(
                    slot, item == null || item.IsAir ? null : item,
                    refreshItemDataFingerprints);
            }

            int equipmentSlots = Math.Min(10, Math.Min(AgentCharacter.EquipmentSlotCount, armor.Length));
            for (int slot = 0; slot < equipmentSlots; slot++)
            {
                Item item = armor[slot];
                changed |= character.SetEquipmentSlot(
                    slot, item == null || item.IsAir ? null : item);
            }

            return changed;
        }


        private bool _hasExtendedStateHash;
        private int _lastExtendedStateHash;

        /// <summary>
        /// Tracks the extended vanilla and modded Player state so server snapshots
        /// are sent when vanity, dyes, immunities, cooldowns or extra slots change.
        /// </summary>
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

                if (stored.ItemData != null)
                {
                    if (!ReferenceEquals(current, stored.ItemData))
                        inventory[slot] = stored.CreateItem();
                    else if (current.stack != stored.Stack)
                        current.stack = stored.Stack;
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

                if (stored.ItemData != null)
                {
                    if (!ReferenceEquals(current, stored.ItemData))
                        armor[slot] = stored.CreateItem();
                    else if (current.stack != stored.Stack)
                        current.stack = stored.Stack;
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