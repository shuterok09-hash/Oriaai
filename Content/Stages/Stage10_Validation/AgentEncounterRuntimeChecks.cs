using System;
using Microsoft.Xna.Framework;
using OriaAI.Content.Stages.Stage07_Campaign;
using Terraria;
using Terraria.ID;

namespace OriaAI.Content.Agents
{
    internal static class AgentEncounterRuntimeChecks
    {
        internal static void Run(AgentPlayerAvatar avatar, Action<bool,string> require)
        {
            // Reserve a disposable NPC slot in an open patch of sky. Save/restore
            // the registered avatar rather than hitting live creatures in the world.
            int slot = Array.FindIndex(Main.npc,0,Main.maxNPCs,n => n == null || !n.active);
            if (slot < 0) { require(false,"stage 7 fixture needs a free NPC slot"); return; }
            var saved = avatar.SaveAgentData();
            NPC original = Main.npc[slot];
            var test = new NPC();
            test.SetDefaults(NPCID.Zombie);
            test.whoAmI = slot; test.active = true; test.life = test.lifeMax = 2000;
            var originalCenter = avatar.Center;
            var center = new Vector2(Main.spawnTileX*16,Math.Max(25,Main.spawnTileY-65)*16);
            try
            {
                avatar.Center = center;
                Main.npc[slot] = test;
                test.Center = center + new Vector2(30,0);
                require(AgentEncounterCombat.Eligible(test,avatar),"stage 7 native hostile is attackable");
                require(!AgentEncounterCombat.IsTerrainSafeShot(ProjectileID.Bomb) &&
                    AgentEncounterCombat.IsTerrainSafeShot(ProjectileID.WoodenArrowFriendly),
                    "stage 7 avoids destructive ammunition before spending resources");
                var vanillaProbe=new AgentOwnedShot();
                require(vanillaProbe.CanHitNPC(null,test) == null && vanillaProbe.CanHitPlayer(null,avatar),
                    "stage 7 human projectiles retain native hit behavior");
                test.friendly = true;
                require(!AgentEncounterCombat.Eligible(test,avatar),"stage 7 friendly not attackable");
                test.friendly = false; test.dontTakeDamage = true;
                require(!AgentEncounterCombat.Eligible(test,avatar),"stage 7 shielded boss parts not attackable");
                test.dontTakeDamage = false;
                var c=avatar.Brain.Character;
                for(int s=0;s<AgentCharacter.InventorySlotCount;s++) c.SetInventorySlot(s,ItemID.None,0);
                for(int s=0;s<AgentCharacter.EquipmentSlotCount;s++) c.SetEquipmentSlot(s,ItemID.None,0);
                c.TryAddItem(ItemID.IronBroadsword,1); avatar.SynchronizeCharacter(c);
                int start=test.life;
                avatar.Brain.UpdateBossCombat();
                require(test.life < start,"stage 7 real server melee reduces hostile NPC health");
                int remaining=test.life; avatar.Brain.UpdateBossCombat();
                require(test.life == remaining,"stage 7 attack cadence prevents repeat damage on next tick");

                c.TryAddItem(ItemID.WoodenBow,1); c.TryAddItem(ItemID.WoodenArrow,3);
                test.Center = center + new Vector2(170,0);
                require(AgentEncounterCombat.ChooseWeapon(c,160).ItemType == ItemID.WoodenBow,
                    "stage 7 switches from short range to an affordable projectile");
                int projectileIndex = -1;
                for (int tick=0; tick<100 && projectileIndex<0; tick++)
                {
                    avatar.Brain.UpdateBossCombat();
                    for (int i=0;i<Main.maxProjectiles;i++)
                        if (Main.projectile[i].active && Main.projectile[i].type==ProjectileID.WoodenArrowFriendly &&
                            Main.projectile[i].owner == avatar.whoAmI) {projectileIndex=i;break;}
                }
                require(projectileIndex>=0 && c.CountItem(ItemID.WoodenArrow)==2,
                    "stage 7 one live arrow consumes exactly one personal ammo");
                if(projectileIndex>=0)
                {
                    var arrow=Main.projectile[projectileIndex];
                    int life=test.life;
                    // Let the real projectile travel from the bow into the stationary NPC.
                    for (int step=0; step<100 && arrow.active && test.life == life; step++)
                        arrow.Update(projectileIndex);
                    require(test.life < life,"stage 7 synthetic owner's arrow deals real damage on dedicated server");
                    arrow.active=false;
                }
                for(int s=0;s<AgentCharacter.InventorySlotCount;s++) c.SetInventorySlot(s,ItemID.None,0);
                c.TryAddItem(ItemID.AmethystStaff,1);
                c.Mana=c.MaxMana=c.EffectiveMaxMana=20; avatar.statMana=20;
                for(int tick=0;tick<110 && c.Mana==20;tick++) avatar.Brain.UpdateBossCombat();
                require(c.Mana<20 && avatar.statMana==c.Mana,"stage 7 a real magic attack debits native and durable mana once");
                Item personal=new Item(ItemID.Musket);
                test.playerInteraction[avatar.whoAmI]=true;
                if (personal.TryGetGlobalItem(out AgentPersonalDrop claim))
                {
                    claim.OnSpawn(personal,test.GetSource_Loot());
                    require(AgentPersonalDrop.BelongsTo(personal,avatar), "stage 7 personal NPC combat drop belongs only to its participant");
                    int second=avatar.whoAmI==0 ? 1 : 0;
                    test.playerInteraction[second]=true;
                    claim.OnSpawn(personal,test.GetSource_Loot());
                    require(!AgentPersonalDrop.BelongsTo(personal,avatar),"stage 7 shared NPC drops not claimed exclusively");
                }
                else require(false,"stage 7 combat drop metadata registered");
                c.Mana=0;require(AgentEncounterCombat.ChooseWeapon(c,150).IsEmpty,"stage 7 exhausted magic weapon is no longer selected");
                require(AgentEncounterCombat.PreferredSpacing(new NPC{type=NPCID.WallofFlesh}) >
                    AgentEncounterCombat.PreferredSpacing(test),"stage 7 wall encounter kites farther than ground enemies");
            }
            finally
            {
                for (int i=0; i<Main.maxProjectiles;i++)
                    if (Main.projectile[i].active && Main.projectile[i].owner==avatar.whoAmI &&
                        Vector2.DistanceSquared(Main.projectile[i].Center,center)<1500*1500) Main.projectile[i].active=false;
                Main.npc[slot]=original; avatar.LoadAgentData(saved); avatar.Center=originalCenter;
            }
        }
    }
}
