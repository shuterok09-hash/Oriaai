using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using OriaAI.Content.Systems;

namespace OriaAI.Content.Agents
{
    public sealed class AgentBossPlan
    {
        public AgentGoalType Goal { get; internal set; }
        public int BossType { get; internal set; }
        public int SummonItemType { get; internal set; }
        public int TargetX { get; internal set; } = -1;
        public int TargetY { get; internal set; } = -1;
        public string Summary { get; internal set; }
    }

    /// <summary>
    /// Orders mandatory vanilla progression encounters, locates active bosses,
    /// and uses only the agent's own summon items. Bosses are spawned through
    /// Terraria's authoritative SpawnOnPlayer path near an active participant.
    /// </summary>
    public static class AgentBossProgressionSystem
    {
        public static AgentBossPlan CreatePlan(AgentCharacter character, int fromTileX, int fromTileY)
        {
            if (TryFindActiveBoss(fromTileX, fromTileY, out NPC activeBoss))
            {
                return new AgentBossPlan
                {
                    Goal = AgentGoalType.DefeatBoss,
                    BossType = activeBoss.type,
                    TargetX = (int)(activeBoss.Center.X / 16f),
                    TargetY = (int)(activeBoss.Center.Y / 16f),
                    Summary = "Fight " + Lang.GetNPCNameValue(activeBoss.type) + " at " +
                        (int)(activeBoss.Center.X / 16f) + "," + (int)(activeBoss.Center.Y / 16f)
                };
            }

            int bossType;
            int summonItem;
            bool needNight = false;
            bool needUnderworld = false;
            bool needDungeon = false;
            bool needTemple = false;

            if (!NPC.downedBoss1)
            {
                bossType = NPCID.EyeofCthulhu;
                summonItem = ItemID.SuspiciousLookingEye;
                needNight = true;
            }
            else if (!NPC.downedBoss2)
            {
                bool crimson = WorldGen.crimson ||
                    (WorldKnowledgeSystem.GetRegionFlags(fromTileX, fromTileY) & WorldBiomeFlags.Crimson) != 0;
                bossType = crimson ? NPCID.BrainofCthulhu : NPCID.EaterofWorldsHead;
                summonItem = crimson ? ItemID.BloodySpine : ItemID.WormFood;
            }
            else if (!NPC.downedBoss3)
            {
                bossType = NPCID.SkeletronHead;
                summonItem = ItemID.None;
                needNight = true;
                needDungeon = true;
            }
            else if (!Main.hardMode)
            {
                bossType = NPCID.WallofFlesh;
                summonItem = ItemID.GuideVoodooDoll;
                needUnderworld = true;
            }
            else if (!NPC.downedMechBoss1)
            {
                bossType = NPCID.TheDestroyer;
                summonItem = ItemID.MechanicalWorm;
            }
            else if (!NPC.downedMechBoss2)
            {
                bossType = NPCID.Retinazer;
                summonItem = ItemID.MechanicalEye;
            }
            else if (!NPC.downedMechBoss3)
            {
                bossType = NPCID.SkeletronPrime;
                summonItem = ItemID.MechanicalSkull;
            }
            else if (!NPC.downedPlantBoss)
            {
                bossType = NPCID.Plantera;
                summonItem = ItemID.None;
            }
            else if (!NPC.downedGolemBoss)
            {
                bossType = NPCID.Golem;
                summonItem = ItemID.LihzahrdPowerCell;
                needTemple = true;
            }
            else if (!NPC.downedAncientCultist)
            {
                bossType = NPCID.CultistBoss;
                summonItem = ItemID.None;
                needDungeon = true;
            }
            else if (!NPC.downedMoonlord)
            {
                if (!AllLunarPillarsDefeated())
                {
                    return new AgentBossPlan
                    {
                        Goal = AgentGoalType.ExploreWorld,
                        Summary = "Lunar event: search for and defeat the Solar, Vortex, Nebula and Stardust pillars before summoning Moon Lord."
                    };
                }

                bossType = NPCID.MoonLordCore;
                summonItem = ItemID.CelestialSigil;
            }
            else
            {
                return new AgentBossPlan
                {
                    Goal = AgentGoalType.ExploreWorld,
                    Summary = "Moon Lord defeated. Continue discovery and optional encounters."
                };
            }

            int targetX = -1;
            int targetY = -1;
            if (needDungeon && WorldKnowledgeSystem.TryFindNearestPoint(
                WorldPointOfInterestKind.Dungeon, fromTileX, fromTileY, out WorldPointOfInterest dungeon))
            {
                targetX = dungeon.X;
                targetY = dungeon.Y;
            }
            else if (needTemple && WorldKnowledgeSystem.TryFindNearestPoint(
                WorldPointOfInterestKind.JungleTemple, fromTileX, fromTileY, out WorldPointOfInterest temple))
            {
                targetX = temple.X;
                targetY = temple.Y;
            }
            else if (bossType == NPCID.Plantera && WorldKnowledgeSystem.TryFindNearestPoint(
                WorldPointOfInterestKind.PlanteraBulb, fromTileX, fromTileY, out WorldPointOfInterest bulb))
            {
                targetX = bulb.X;
                targetY = bulb.Y;
                TryActivatePlanteraBulb(character, fromTileX, fromTileY, bulb);
            }
            else if (needUnderworld)
            {
                targetX = Math.Max(10, Math.Min(Main.maxTilesX - 10, Main.spawnTileX));
                targetY = Math.Max(Main.UnderworldLayer + 10, Main.maxTilesY - 80);
            }

            if (summonItem > ItemID.None && character.CountItem(summonItem) > 0 &&
                CanSummonHere(bossType, fromTileX, fromTileY, needNight, needUnderworld, needDungeon, needTemple))
            {
                if (TrySummon(character, bossType, summonItem, fromTileX, fromTileY))
                {
                    return new AgentBossPlan
                    {
                        Goal = AgentGoalType.DefeatBoss,
                        BossType = bossType,
                        TargetX = fromTileX,
                        TargetY = fromTileY,
                        Summary = "Summoned " + Lang.GetNPCNameValue(bossType) +
                            " with the agent's own " + Lang.GetItemNameValue(summonItem) + "."
                    };
                }
            }
            else if (summonItem == ItemID.None &&
                CanSummonHere(bossType, fromTileX, fromTileY, needNight, needUnderworld, needDungeon, needTemple))
            {
                if (TrySpawnWithoutItem(bossType, fromTileX, fromTileY))
                {
                    return new AgentBossPlan
                    {
                        Goal = AgentGoalType.DefeatBoss,
                        BossType = bossType,
                        TargetX = fromTileX,
                        TargetY = fromTileY,
                        Summary = "Started the " + Lang.GetNPCNameValue(bossType) + " encounter."
                    };
                }
            }

            string requirement = summonItem > ItemID.None
                ? "Acquire " + Lang.GetItemNameValue(summonItem)
                : "Reach the encounter location";
            if (needNight && Main.dayTime)
                requirement += " · wait until night";
            if (needUnderworld && fromTileY < Main.UnderworldLayer)
                requirement += " · travel to the Underworld";
            if (needDungeon && targetX < 0)
                requirement += " · locate the Dungeon";
            if (needTemple && targetX < 0)
                requirement += " · locate the Jungle Temple";
            if (bossType == NPCID.Plantera && targetX < 0)
                requirement += " · search the Underground Jungle for a bulb";

            return new AgentBossPlan
            {
                Goal = summonItem > ItemID.None ? AgentGoalType.PrepareForBoss : AgentGoalType.FindStructure,
                BossType = bossType,
                SummonItemType = summonItem,
                TargetX = targetX,
                TargetY = targetY,
                Summary = "Next progression boss: " + Lang.GetNPCNameValue(bossType) + " · " + requirement
            };
        }

        public static bool TryFindActiveBoss(int fromTileX, int fromTileY, out NPC result)
        {
            result = null;
            long bestDistance = long.MaxValue;

            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                bool lunarPillar = npc.type == NPCID.LunarTowerSolar ||
                    npc.type == NPCID.LunarTowerVortex ||
                    npc.type == NPCID.LunarTowerNebula ||
                    npc.type == NPCID.LunarTowerStardust;
                if (!npc.active || (!npc.boss && !lunarPillar) || npc.life <= 0)
                    continue;

                long dx = (int)(npc.Center.X / 16f) - fromTileX;
                long dy = (int)(npc.Center.Y / 16f) - fromTileY;
                long distance = dx * dx + dy * dy;
                if (distance >= bestDistance)
                    continue;

                bestDistance = distance;
                result = npc;
            }

            return result != null;
        }

        private static bool CanSummonHere(
            int bossType, int tileX, int tileY, bool needNight, bool needUnderworld,
            bool needDungeon, bool needTemple)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || NPC.AnyNPCs(bossType))
                return false;
            if (needNight && Main.dayTime)
                return false;
            if (needUnderworld && tileY < Main.UnderworldLayer)
                return false;
            if (needDungeon &&
                (WorldKnowledgeSystem.GetRegionFlags(tileX, tileY) & WorldBiomeFlags.Dungeon) == 0)
                return false;
            if (needTemple &&
                (WorldKnowledgeSystem.GetRegionFlags(tileX, tileY) & WorldBiomeFlags.JungleTemple) == 0)
                return false;
            if (bossType == NPCID.WallofFlesh && !NPC.AnyNPCs(NPCID.Guide))
                return false;
            if (bossType == NPCID.MoonLordCore && !AllLunarPillarsDefeated())
                return false;

            return FindNearbyPlayer(tileX, tileY) >= 0;
        }

        private static bool AllLunarPillarsDefeated()
        {
            return NPC.downedTowerSolar && NPC.downedTowerVortex &&
                NPC.downedTowerNebula && NPC.downedTowerStardust &&
                !NPC.AnyNPCs(NPCID.LunarTowerSolar) &&
                !NPC.AnyNPCs(NPCID.LunarTowerVortex) &&
                !NPC.AnyNPCs(NPCID.LunarTowerNebula) &&
                !NPC.AnyNPCs(NPCID.LunarTowerStardust);
        }

        private static int FindNearbyPlayer(int tileX, int tileY)
        {
            int bestPlayer = -1;
            float bestDistance = 120f * 16f;
            Vector2 position = new Vector2(tileX * 16f, tileY * 16f);

            for (int i = 0; i < Main.maxPlayers; i++)
            {
                Player player = Main.player[i];
                if (player == null || !player.active || player.dead)
                    continue;

                float distance = Vector2.Distance(player.Center, position);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestPlayer = i;
                }
            }

            return bestPlayer;
        }

        private static bool TrySummon(AgentCharacter character, int bossType, int summonItem, int tileX, int tileY)
        {
            if (character.CountItem(summonItem) <= 0)
                return false;

            int playerIndex = FindNearbyPlayer(tileX, tileY);
            if (playerIndex < 0)
                return false;

            NPC.SpawnOnPlayer(playerIndex, bossType);
            if (bossType == NPCID.Retinazer && !NPC.AnyNPCs(NPCID.Retinazer) && !NPC.AnyNPCs(NPCID.Spazmatism))
                return false;
            if (!NPC.AnyNPCs(bossType))
                return false;

            character.RemoveItem(summonItem, 1);
            if (bossType == NPCID.Retinazer && !NPC.AnyNPCs(NPCID.Spazmatism))
                NPC.NewNPC(Main.player[playerIndex].GetSource_FromThis(),
                    (int)Main.player[playerIndex].Center.X,
                    (int)Main.player[playerIndex].Center.Y - 200,
                    NPCID.Spazmatism);
            return true;
        }

        private static bool TrySpawnWithoutItem(int bossType, int tileX, int tileY)
        {
            if (bossType == NPCID.Plantera)
                return TryActivateNearbyPlanteraBulb(tileX, tileY);

            int playerIndex = FindNearbyPlayer(tileX, tileY);
            if (playerIndex < 0)
                return false;

            NPC.SpawnOnPlayer(playerIndex, bossType);
            return NPC.AnyNPCs(bossType);
        }

        private static bool TryActivatePlanteraBulb(
            AgentCharacter character, int fromTileX, int fromTileY, WorldPointOfInterest bulb)
        {
            if (NPC.AnyNPCs(NPCID.Plantera))
                return true;

            long dx = bulb.X - fromTileX;
            long dy = bulb.Y - fromTileY;
            if (dx * dx + dy * dy > 36L || FindNearbyPlayer(fromTileX, fromTileY) < 0)
                return false;

            Tile tile = Framing.GetTileSafely(bulb.X, bulb.Y);
            if (tile.HasTile && tile.TileType == TileID.PlanteraBulb)
                WorldGen.KillTile(bulb.X, bulb.Y, fail: false, effectOnly: false, noItem: true);
            return NPC.AnyNPCs(NPCID.Plantera);
        }

        private static bool TryActivateNearbyPlanteraBulb(int tileX, int tileY)
        {
            if (!WorldKnowledgeSystem.TryFindNearestPoint(
                WorldPointOfInterestKind.PlanteraBulb, tileX, tileY, out WorldPointOfInterest bulb))
                return false;

            return TryActivatePlanteraBulb(null, tileX, tileY, bulb);
        }
    }
}