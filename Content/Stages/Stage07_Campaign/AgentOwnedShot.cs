using System;
using System.Collections.Generic;
using System.IO;
using OriaAI.Content.Agents;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace OriaAI.Content.Stages.Stage07_Campaign
{
    // Vanilla delegates friendly missile/NPC hits to the projectile owner's game
    // client. A synthetic Player has no such client. Keep its actual projectile
    // motion and collision; resolve only explicitly agent-launched hits on authority.
    public sealed class AgentOwnedShot : GlobalProjectile
    {
        public override bool InstancePerEntity => true;
        private AgentPlayerAvatar _shooter;
        private bool _managed, _checking;
        private HashSet<int> _struck;
        internal void Bind(AgentPlayerAvatar shooter) { _shooter=shooter; _managed=true; }
        public override void SendExtraAI(Projectile p,BitWriter bits,BinaryWriter data) => bits.WriteBit(_managed);
        public override void ReceiveExtraAI(Projectile p,BitReader bits,BinaryReader data)
        {
            bool serverMark = bits.ReadBit();
            if (Main.netMode == NetmodeID.MultiplayerClient) _managed=serverMark;
        }
        public override bool? CanHitNPC(Projectile p,NPC npc) => _managed && !_checking ? false : null;
        public override bool CanHitPvp(Projectile p,Player player) => !_managed;
        public override bool CanHitPlayer(Projectile p,Player player) => !_managed;
        public override void OnKill(Projectile p,int timeLeft)
        {
            if (_managed && Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.KillProjectile,number:p.identity,number2:p.owner);
        }

        public override void PostAI(Projectile p)
        {
            if (!_managed || Main.netMode == NetmodeID.MultiplayerClient || !p.active) return;
            if (_shooter == null || !_shooter.active || _shooter.dead || p.owner<0 ||
                p.owner>=Main.maxPlayers || !ReferenceEquals(Main.player[p.owner],_shooter))
            { p.Kill(); return; }
            if (!p.friendly || p.damage<=0 || ProjectileLoader.CanDamage(p)==false) return;
            var hitbox=p.Hitbox;
            ProjectileLoader.ModifyDamageHitbox(p,ref hitbox);
            for (int i=0;i<Main.maxNPCs && p.active;i++)
            {
                NPC npc=Main.npc[i];
                if (!AgentEncounterCombat.Eligible(npc,_shooter) || (_struck?.Contains(i) ?? false) ||
                    !p.Colliding(hitbox,npc.Hitbox) || (p.ownerHitCheck && !AgentEncounterCombat.CanSee(_shooter,npc))) continue;
                bool? allowed;
                _checking=true;
                try { allowed=CombinedHooks.CanHitNPCWithProj(p,npc); }
                finally { _checking=false; }
                if (allowed == false) continue;
                (_struck ??= new HashSet<int>()).Add(i);
                int dir = p.velocity.X<0 ? -1 : 1;
                var modifiers=npc.GetIncomingStrikeModifiers(p.DamageType,dir);
                modifiers.ArmorPenetration+=p.ArmorPenetration;
                CombinedHooks.ModifyHitNPCWithProj(p,npc,ref modifiers);
                var hit=modifiers.ToHitInfo(p.damage, p.DamageType.UseStandardCritCalcs && Main.rand.Next(100)<p.CritChance,
                    p.knockBack,true,_shooter.luck);
                npc.PlayerInteraction(p.owner);
                int dealt=npc.StrikeNPC(hit,noPlayerInteraction:true);
                if (Main.netMode==NetmodeID.Server) NetMessage.SendStrikeNPC(npc,hit);
                CombinedHooks.OnHitNPCWithProj(p,npc,hit,dealt);
                if (p.penetrate>0 && --p.penetrate==0) p.Kill();
            }
        }
    }
}
