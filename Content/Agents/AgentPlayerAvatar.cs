using System;
using Microsoft.Xna.Framework;
using OriaAI.Content.Agents;
using Terraria;
using Terraria.ModLoader;

namespace OriaAI.Content.Agents
{
    /// <summary>
    /// A real Terraria Player instance used as the agent's renderable and
    /// temporary world-facing player representation. Persistent data remains
    /// in AgentCharacter; this object is rebuilt from that data.
    /// </summary>
    public sealed class AgentPlayerAvatar : Player
    {
        private string _appearanceId = string.Empty;

        public AgentPlayerAvatar() : base()
        {
            active = true;
            dead = false;
            ghost = false;
            hostile = false;
            team = 0;
            name = "OriaAI";
            Male = true;
            isDisplayDollOrInanimate = false;
        }

        public void Synchronize(
            AgentCharacter character,
            NPC actor,
            bool knockedOut,
            Vector2? physicalVelocity = null,
            Vector2? movementIntent = null,
            bool jumpRequested = false)
        {
            if (character == null || actor == null)
                return;

            if (!string.Equals(_appearanceId, character.Id, StringComparison.Ordinal))
                ApplyStableAppearance(character.Id);

            active = true;
            dead = knockedOut;
            ghost = false;
            hostile = false;
            team = 0;
            name = string.IsNullOrWhiteSpace(character.Name) ? "Explorer" : character.Name;

            width = actor.width;
            height = actor.height;
            direction = actor.direction == 0 ? 1 : actor.direction;
            gravDir = 1f;
            velocity = physicalVelocity ?? actor.velocity;
            position = new Vector2(
                actor.position.X + (actor.width - width) * 0.5f,
                actor.position.Y + actor.height - height);
            fullRotation = actor.rotation;
            fullRotationOrigin = new Vector2(width * 0.5f, height * 0.5f);

            statLifeMax = Math.Max(1, character.MaxLife);
            statLifeMax2 = Math.Max(statLifeMax, character.EffectiveMaxLife);
            statLife = knockedOut
                ? 0
                : Math.Max(1, Math.Min(character.EffectiveMaxLife, character.Life));
            statManaMax = Math.Max(0, character.MaxMana);
            statManaMax2 = Math.Max(statManaMax, character.EffectiveMaxMana);
            statMana = Math.Max(0, Math.Min(character.EffectiveMaxMana, character.Mana));

            // The regular Player.Update path recalculates defense and accessory
            // modifiers from the actual equipment slots. Do not write statDefense
            // here: ResetEffects/UpdateEquips own that calculation.
            SynchronizeInventory(character);
            SynchronizeVisibleEquipment(character);

            if (movementIntent.HasValue)
                SetAgentControls(movementIntent.Value, jumpRequested);
        }

        public void SetAgentControls(Vector2 movementIntent, bool jumpRequested)
        {
            controlLeft = movementIntent.X < -0.05f;
            controlRight = movementIntent.X > 0.05f;
            controlJump = jumpRequested;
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
            // Agent slots 0-2 are armor; 3-9 are all seven vanilla functional
            // accessory slots. Weapon and tool occupy private slots 10 and 11.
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
                case 0:
                    skinColor = new Color(255, 224, 189);
                    break;
                case 1:
                    skinColor = new Color(231, 190, 145);
                    break;
                case 2:
                    skinColor = new Color(198, 143, 104);
                    break;
                case 3:
                    skinColor = new Color(150, 103, 75);
                    break;
                default:
                    skinColor = new Color(112, 78, 62);
                    break;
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