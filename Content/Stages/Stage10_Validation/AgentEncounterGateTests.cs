using System;
using Terraria;
using Terraria.ID;

namespace OriaAI.Content.Agents
{
    internal static class AgentEncounterGateTests
    {
        internal static void Run(AgentPlayerAvatar player, Action<bool,string> require)
        {
            // Plan with no avatar: no summon/destruction is allowed even if test
            // inventory supplies every item. Restore all fixture flags immediately.
            bool[] flags={ NPC.downedBoss1,NPC.downedBoss2,NPC.downedBoss3,Main.hardMode,
                NPC.downedMechBoss1,NPC.downedMechBoss2,NPC.downedMechBoss3,NPC.downedPlantBoss,
                NPC.downedGolemBoss,NPC.downedAncientCultist,NPC.downedMoonlord,NPC.LunarApocalypseIsUp };
            int timer=NPC.MoonLordCountdown;
            try
            {
                if (AgentBossProgressionSystem.TryFindActiveBoss(Main.spawnTileX,Main.spawnTileY,out _))
                    return; // Running the console suite must not disturb another live encounter.
                NPC.downedBoss1=NPC.downedBoss2=NPC.downedBoss3=true;
                NPC.downedMechBoss1=NPC.downedMechBoss2=NPC.downedMechBoss3=false;
                NPC.downedPlantBoss=NPC.downedGolemBoss=NPC.downedAncientCultist=NPC.downedMoonlord=false;
                NPC.LunarApocalypseIsUp=false;
                NPC.MoonLordCountdown=0;
                Main.hardMode=false;
                AgentCharacter c=new AgentCharacter("Campaign gates");
                c.TryAddItem(ItemID.GuideVoodooDoll,1);
                AgentBossPlan Make() => AgentBossProgressionSystem.CreatePlan(c,Main.spawnTileX,Main.spawnTileY,null);
                AgentBossPlan wall=Make();
                require(wall.BossType==NPCID.WallofFlesh && wall.TargetY>=Main.UnderworldLayer &&
                    c.CountItem(ItemID.GuideVoodooDoll)==1 && !NPC.AnyNPCs(NPCID.WallofFlesh),
                    "campaign: Underworld destination; unowned avatar cannot spend a doll or directly spawn the Wall");
                Main.hardMode=true;
                require(Make().BossType==NPCID.TheDestroyer && AgentBossProgressionSystem.IsNightSummon(NPCID.TheDestroyer) &&
                    AgentBossProgressionSystem.IsNightSummon(NPCID.Retinazer) && AgentBossProgressionSystem.IsNightSummon(NPCID.SkeletronPrime),
                    "campaign: all three mechanical summons require night");
                NPC.downedMechBoss1=NPC.downedMechBoss2=NPC.downedMechBoss3=true;
                require(Make().BossType==NPCID.Plantera && !NPC.AnyNPCs(NPCID.Plantera),"campaign: Plantera requires a real bulb");
                NPC.downedPlantBoss=true;
                require(Make().SummonItemType==ItemID.LihzahrdPowerCell && !NPC.AnyNPCs(NPCID.Golem),
                    "campaign: Golem requires a power cell and actual altar");
                NPC.downedGolemBoss=true;
                AgentBossPlan ritual=Make();
                require(ritual.BossType==NPCID.CultistBoss && Math.Abs(ritual.TargetX-Main.dungeonX)>=55 &&
                    !NPC.AnyNPCs(NPCID.CultistBoss),"campaign: wait clear of the dungeon for the native cultist ritual");
                NPC.downedAncientCultist=true; NPC.MoonLordCountdown=120;
                require(Make().BossType==NPCID.MoonLordCore && Make().SummonItemType==ItemID.None && !NPC.AnyNPCs(NPCID.MoonLordCore),
                    "campaign: natural impending doom needs no sigil or direct core spawn");
                NPC.MoonLordCountdown=0; NPC.LunarApocalypseIsUp=true;
                require(Make().SummonItemType==ItemID.None && AgentBossProgressionSystem.IsTower(NPCID.LunarTowerStardust),
                    "campaign: unfinished lunar event waits for actual towers, not historical kill flags");
                NPC.LunarApocalypseIsUp=false;
                require(Make().BossType==NPCID.CultistBoss,"campaign: failed lunar run can retry through the ritual without a sigil");
                NPC.downedMoonlord=true;
                require(Make().Goal==AgentGoalType.ExploreWorld,"campaign: Moon Lord defeat returns the agent to exploration");
            }
            finally
            {
                NPC.downedBoss1=flags[0];NPC.downedBoss2=flags[1];NPC.downedBoss3=flags[2];Main.hardMode=flags[3];
                NPC.downedMechBoss1=flags[4];NPC.downedMechBoss2=flags[5];NPC.downedMechBoss3=flags[6];
                NPC.downedPlantBoss=flags[7];NPC.downedGolemBoss=flags[8];NPC.downedAncientCultist=flags[9];
                NPC.downedMoonlord=flags[10];NPC.LunarApocalypseIsUp=flags[11];NPC.MoonLordCountdown=timer;
            }
        }
    }
}
