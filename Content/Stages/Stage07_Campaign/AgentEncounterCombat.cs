using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using OriaAI.Content.Agents;

namespace OriaAI.Content.Stages.Stage07_Campaign
{
    // Acquisition uses native chaseability; a campaign landmark is not necessarily a target
    // (e.g. a shielded tower, a closed Moon Lord core, or an invulnerable Golem body).
    internal static class AgentEncounterCombat
    {
        public const int SenseRange = 1100;
        internal static bool IsTower(int type) =>
            type == NPCID.LunarTowerSolar || type == NPCID.LunarTowerVortex ||
            type == NPCID.LunarTowerNebula || type == NPCID.LunarTowerStardust;

        internal static bool IsRitualist(int type) =>
            type == NPCID.CultistArcherBlue || type == NPCID.CultistDevote;

        internal static bool Eligible(NPC npc, Player owner)
        {
            if (npc == null || !npc.active || npc.life <= 0 || npc.immortal || npc.dontTakeDamage ||
                npc.friendly || npc.townNPC || npc.type == NPCID.TargetDummy || npc.type == NPCID.CultistBossClone)
                return false;
            if (IsRitualist(npc.type))
                return NPC.downedGolemBoss && !NPC.LunarApocalypseIsUp && !NPC.AnyNPCs(NPCID.CultistBoss);
            return npc.CanBeChasedBy(owner) && (npc.damage > 0 || npc.boss || npc.realLife >= 0 ||
                IsTower(npc.type) || npc.type == NPCID.MoonLordHand || npc.type == NPCID.MoonLordHead);
        }

        internal static int Priority(NPC npc)
        {
            if (npc.type == NPCID.MoonLordCore || IsTower(npc.type)) return 4;
            if (npc.type == NPCID.Creeper || npc.type == NPCID.MoonLordHead || npc.type == NPCID.MoonLordHand ||
                npc.type == NPCID.GolemHead || npc.type == NPCID.SkeletronHand || IsRitualist(npc.type)) return 3;
            return npc.boss ? 2 : 1;
        }

        internal static NPC SelectTarget(Player owner, int previousSlot, int previousType)
        {
            if (owner == null || !owner.active || owner.dead) return null;
            NPC best = null;
            float bestScore = float.MinValue;
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                if (!Eligible(npc, owner)) continue;
                float distanceSquared = Vector2.DistanceSquared(owner.Center, npc.Center);
                if (distanceSquared > SenseRange * SenseRange || !CanSee(owner,npc)) continue;
                float score = Priority(npc) * 400f - (float)Math.Sqrt(distanceSquared);
                if (i == previousSlot && npc.type == previousType) score += 100f;
                if (score > bestScore) { bestScore = score; best = npc; }
            }
            return best;
        }

        internal static bool CanSee(Player owner, NPC npc) =>
            Collision.CanHitLine(owner.position, owner.width, owner.height, npc.position, npc.width, npc.height);

        internal static bool IsTerrainSafeShot(int type) =>
            type > ProjectileID.None && type < ProjectileLoader.ProjectileCount &&
            ContentSamples.ProjectilesByType.TryGetValue(type,out Projectile projectile) &&
            projectile.aiStyle != ProjAIStyleID.Explosive && !ProjectileID.Sets.Explosive[type];

        internal static float Reach(Item item)
        {
            if (item == null || item.IsAir || item.damage <= 0 || item.ammo > 0 || item.channel || item.sentry)
                return 0f;
            if (item.shoot <= ProjectileID.None)
                return item.noMelee ? 0f : MathHelper.Clamp(24f + Math.Max(item.width,item.height) * item.scale, 40f, 130f);
            if (!IsTerrainSafeShot(item.shoot) || !ContentSamples.ProjectilesByType.TryGetValue(item.shoot,out Projectile p) ||
                p.minion || p.sentry || p.hostile || p.aiStyle == ProjAIStyleID.Hook) return 0f;
            if (p.aiStyle == ProjAIStyleID.ShortSword || p.aiStyle == ProjAIStyleID.Spear)
                return p.aiStyle == ProjAIStyleID.ShortSword ? 56f : 100f;
            // Do not invoke arbitrary owner-client-only ModItem firing behavior on the server.
            // Passive registrations with standard shot metadata remain usable.
            return item.shootSpeed > 0f && p.friendly ? SenseRange : 0f;
        }

        internal static float DistanceToHitbox(Player owner, NPC npc)
        {
            Vector2 a = owner.Center;
            Vector2 nearest = new Vector2(MathHelper.Clamp(a.X, npc.Left.X,npc.Right.X),
                MathHelper.Clamp(a.Y,npc.Top.Y,npc.Bottom.Y));
            return Vector2.Distance(a,nearest);
        }

        internal static AgentItemStack ChooseWeapon(AgentCharacter character, float distance)
        {
            AgentItemStack best = default;
            long scoreBest = -1;
            AgentCombatClass preferred = character.PreferredCombatClass;
            for (int i = 0; i < AgentCharacter.InventorySlotCount + AgentCharacter.EquipmentSlotCount; i++)
            {
                AgentItemStack s = i < AgentCharacter.InventorySlotCount ? character.GetInventorySlot(i)
                    : character.GetEquipmentSlot(i-AgentCharacter.InventorySlotCount);
                if (s.IsEmpty || !character.CanUseWeaponItemType(s.ItemType)) continue;
                Item item = ContentSamples.ItemsByType[s.ItemType];
                float reach = Reach(item);
                if (reach <= 0) continue;
                if (reach > 130f && (!character.TryGetShotAmmo(s.ItemType,out int shot,out _,out _) ||
                    !IsTerrainSafeShot(shot))) continue;
                long score = AgentCharacter.GetWeaponLoadoutScoreForItem(s.ItemType,preferred);
                // Weapon at hand wins over an unusable one; if all are out of range, keep a
                // real melee weapon and let navigation approach rather than firing at air.
                if (distance <= reach) score += 1L << 45;
                if (score > scoreBest) { scoreBest = score; best = s; }
            }
            return best;
        }

        internal static int PreferredSpacing(NPC target)
        {
            if (target.type == NPCID.WallofFlesh || target.type == NPCID.WallofFleshEye) return 440;
            if (IsTower(target.type) || target.type == NPCID.MoonLordCore || target.type == NPCID.MoonLordHand ||
                target.type == NPCID.MoonLordHead) return 350;
            if (target.boss || target.noGravity) return 260;
            return 155;
        }
    }
}
