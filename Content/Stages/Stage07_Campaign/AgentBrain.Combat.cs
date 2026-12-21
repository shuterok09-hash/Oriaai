using System;
using Microsoft.Xna.Framework;
using OriaAI.Content.Stages.Stage07_Campaign;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace OriaAI.Content.Agents
{
    public sealed partial class AgentBrain
    {
        private int _combatTargetSlot = -1, _combatTargetType = -1, _senseTimer;
        private int _combatApproach, _campaignPlanningTurns;
        private bool _combatHold;
        private bool HasCombatTarget => _combatTargetSlot >= 0;

        internal void UpdateBossCombat()
        {
            _combatApproach = 0;
            _combatHold = false;
            if (Main.netMode == NetmodeID.MultiplayerClient || !_player.active || _player.dead) return;
            if (_bossAttackTimer > 0) _bossAttackTimer--;
            if (_senseTimer > 0) _senseTimer--;
            NPC target = _combatTargetSlot >= 0 && _combatTargetSlot < Main.maxNPCs ? Main.npc[_combatTargetSlot] : null;
            bool valid = target != null && target.type == _combatTargetType &&
                AgentEncounterCombat.Eligible(target,_player) &&
                Vector2.DistanceSquared(_player.Center,target.Center) <= AgentEncounterCombat.SenseRange * AgentEncounterCombat.SenseRange;
            if (_senseTimer == 0 || (!valid && _combatTargetSlot >= 0))
            {
                target = AgentEncounterCombat.SelectTarget(_player,_combatTargetSlot,_combatTargetType);
                _combatTargetSlot = target?.whoAmI ?? -1;
                _combatTargetType = target?.type ?? -1;
                _senseTimer = 12;
            }
            else if (!valid) return;
            if (target == null) return;

            float distance = AgentEncounterCombat.DistanceToHitbox(_player,target);
            AgentItemStack chosen = AgentEncounterCombat.ChooseWeapon(_character,distance);
            if (chosen.IsEmpty) return;
            Item sample = ContentSamples.ItemsByType[chosen.ItemType];
            float reach = AgentEncounterCombat.Reach(sample);
            int toward = Math.Sign(target.Center.X-_player.Center.X);
            int spacing = reach > 130f ? AgentEncounterCombat.PreferredSpacing(target) : Math.Max(12,(int)reach-12);
            float horizontalGap = Math.Abs(target.Center.X-_player.Center.X) - (target.width+_player.width)*0.5f;
            if (horizontalGap > spacing + 32) _combatApproach = toward;
            else if (reach > 130f && horizontalGap < spacing - 52) _combatApproach = -toward;
            else _combatHold = true;
            if (_bossAttackTimer > 0 || distance > reach || !AgentEncounterCombat.CanSee(_player,target)) return;

            Item weapon = chosen.CreateItem();
            int direction = toward == 0 ? (_player.direction < 0 ? -1 : 1) : toward;
            int manaCost = weapon.mana == 0 ? 0 : _player.GetManaCost(weapon);
            if (manaCost > _character.Mana || (manaCost > 0 && !_player.CheckMana(weapon,manaCost,false,true))) return;
            int damage = Math.Max(1,_player.GetWeaponDamage(weapon));
            float kb = _player.GetWeaponKnockback(weapon,weapon.knockBack);
            if (reach > 130f)
            {
                if (!_character.TryGetShotAmmo(weapon.type, out int projectileType, out int bonusDamage, out int ammoItem) ||
                    !AgentEncounterCombat.IsTerrainSafeShot(projectileType))
                    return;
                Vector2 aim = target.Center - _player.Center;
                float len = aim.Length();
                Vector2 velocity = len > 0.01f ? aim / len * Math.Max(1f,weapon.shootSpeed) : Vector2.UnitX * direction;
                int index = Projectile.NewProjectile(_player.GetSource_ItemUse_WithPotentialAmmo(weapon,ammoItem),
                    _player.Center,velocity,projectileType,damage+bonusDamage,kb,_player.whoAmI);
                if (index < 0 || index >= Main.maxProjectiles) return;
                if (ammoItem > 0 && ContentSamples.ItemsByType[ammoItem].consumable)
                    _character.RemoveItem(ammoItem,1);
                Main.projectile[index].GetGlobalProjectile<AgentOwnedShot>().Bind(_player);
                Main.projectile[index].netUpdate = true;
                // The native owner is synthetic and cannot announce shots to peers.
                if (Main.netMode == NetmodeID.Server)
                    NetMessage.SendData(MessageID.SyncProjectile,number:index);
            }
            else
            {
                if (ItemLoader.CanHitNPC(weapon,_player,target) == false) return;
                _player.ApplyDamageToNPC(target,damage,kb,direction,Main.rand.Next(100) < _player.GetWeaponCrit(weapon), weapon.DamageType);
            }
            if (manaCost > 0)
            {
                _player.CheckMana(weapon,manaCost,true,true);
                _character.Mana = _player.statMana;
                _player.manaRegenDelay = Math.Max(_player.manaRegenDelay, 60);
            }
            _bossAttackTimer = Math.Max(1,(int)Math.Ceiling(Math.Max(1,weapon.useTime) /
                Math.Max(0.1f,_player.GetTotalAttackSpeed(weapon.DamageType))));
            MarkStateDirty();
        }
    }
}
