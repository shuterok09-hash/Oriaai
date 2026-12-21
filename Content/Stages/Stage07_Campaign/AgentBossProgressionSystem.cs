using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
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

    /// <summary>Plan against real actors, landmarks and the engine's world/event state.
    /// No progression flags are advanced by an agent. The engine resolves boss defeats,
    /// doll sacrifice, ritual transitions, pillar shields and impending doom.</summary>
    public static class AgentBossProgressionSystem
    {
        private static AgentBossPlan Plan(int boss, int item, string summary, int x = -1, int y = -1,
            AgentGoalType goal = AgentGoalType.PrepareForBoss)
            => new AgentBossPlan { Goal = goal, BossType = boss, SummonItemType = item, TargetX = x, TargetY = y, Summary = summary };

        private static bool ActivePlayer(Player p)
            => Main.netMode != NetmodeID.MultiplayerClient && p != null && p.active && !p.dead &&
            p.whoAmI >= 0 && p.whoAmI < Main.maxPlayers && ReferenceEquals(Main.player[p.whoAmI], p);

        private static bool Within(Player p, Point tile)
            => tile.X >= 0 && tile.Y >= 0 && p.IsInTileInteractionRange(tile.X, tile.Y, TileReachCheckSettings.Simple);

        private static Point Position(NPC n) => n.Center.ToTileCoordinates();

        private static Point Marker(WorldPointOfInterestKind kind, int x, int y)
            => WorldKnowledgeSystem.TryFindNearestPoint(kind,x,y,out WorldPointOfInterest v)
                ? new Point(v.X,v.Y) : new Point(-1,-1);

        private static bool LavaAt(int x, int y)
        {
            if (!WorldGen.InWorld(x, y, 2) || y < Main.UnderworldLayer || WorldGen.SolidTile(x,y))
                return false;
            Tile tile = Framing.GetTileSafely(x,y);
            return tile.LiquidAmount >= 100 && tile.LiquidType == LiquidID.Lava;
        }

        // Local live checks work even before the incremental world index is ready.
        private static Point Nearby(int x, int y, Func<int,int,bool> accept)
        {
            Point best = new Point(-1,-1); int distance = int.MaxValue;
            for (int a = x-5; a <= x+5; a++)
                for (int b = y-5; b <= y+5; b++)
                {
                    int d = (a-x)*(a-x)+(b-y)*(b-y);
                    if (d >= distance || !WorldGen.InWorld(a,b,2) || !accept(a,b)) continue;
                    distance = d; best = new Point(a,b);
                }
            return best;
        }

        private static Point LiveTileOrMarker(int x, int y, int type, WorldPointOfInterestKind kind)
        {
            Point local = Nearby(x,y,(a,b) => {
                Tile tile = Framing.GetTileSafely(a,b);
                return tile.HasTile && !tile.IsActuated && tile.TileType == type &&
                    (kind != WorldPointOfInterestKind.LockedTempleDoor || WorldGen.IsLockedDoor(a,b));
            });
            return local.X >= 0 ? local : Marker(kind,x,y);
        }

        private static bool Spend(AgentCharacter character, Player player, int type)
        {
            bool removed = character.RemoveItem(type,1) == 1;
            if (removed && player is AgentPlayerAvatar avatar) avatar.SynchronizeCharacter(character);
            return removed;
        }

        // Dedicated-server synthetic Players do not receive a human client's zone
        // packet. Sum Terraria's own per-tile biome weights in the vanilla scan
        // rectangle, without exporting SceneMetrics into the shared Main state.
        private static bool InEvilBiome(Player player, bool crimson)
        {
            if (player == null) return false;
            if (Main.netMode != NetmodeID.Server && (crimson ? player.ZoneCrimson : player.ZoneCorrupt)) return true;
            Point p=player.Center.ToTileCoordinates();
            var weights=crimson ? (Main.remixWorld ? TileID.Sets.RemixCrimsonBiome : TileID.Sets.CrimsonBiome) :
                (Main.remixWorld ? TileID.Sets.RemixCorruptBiome : TileID.Sets.CorruptBiome);
            int evil=0, hallow=0;
            int left=Math.Max(1,p.X-Main.buffScanAreaWidth/2), top=Math.Max(1,p.Y-Main.buffScanAreaHeight/2);
            int right=Math.Min(Main.maxTilesX-1,p.X+(Main.buffScanAreaWidth+1)/2);
            int bottom=Math.Min(Main.maxTilesY-1,p.Y+(Main.buffScanAreaHeight+1)/2);
            for (int a=left;a<right;a++) for (int b=top;b<bottom;b++) {
                Tile tile=Framing.GetTileSafely(a,b);
                if (!tile.HasTile || tile.IsActuated) continue;
                evil+=weights[tile.TileType]; hallow+=TileID.Sets.HallowBiome[tile.TileType];
            }
            return evil-Math.Max(0,hallow) >= (crimson ? SceneMetrics.CrimsonTileThreshold : SceneMetrics.CorruptionTileThreshold);
        }

        internal static bool IsNightSummon(int type) => type == NPCID.EyeofCthulhu || type == NPCID.SkeletronHead ||
            type == NPCID.TheDestroyer || type == NPCID.Retinazer || type == NPCID.SkeletronPrime;

        internal static bool IsTower(int type) => type == NPCID.LunarTowerSolar || type == NPCID.LunarTowerVortex ||
            type == NPCID.LunarTowerNebula || type == NPCID.LunarTowerStardust;
        internal static bool IsRitualist(int type) => type == NPCID.CultistDevote || type == NPCID.CultistArcherBlue;

        public static bool TryFindActiveBoss(int fromTileX, int fromTileY, out NPC result)
        {
            result = null; long best = long.MaxValue;
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                if (npc == null || !npc.active || npc.life <= 0 ||
                    (!npc.boss && !IsTower(npc.type) && !(NPC.downedGolemBoss && !NPC.downedMoonlord && IsRitualist(npc.type)))) continue;
                Point p = Position(npc); long dx = p.X-fromTileX, dy=p.Y-fromTileY, d=dx*dx+dy*dy;
                if (d < best) { best=d; result=npc; }
            }
            return result != null;
        }

        public static AgentBossPlan CreatePlan(AgentCharacter character, int fromTileX, int fromTileY, Player agentPlayer)
        {
            int x = fromTileX, y = fromTileY;
            if (TryFindActiveBoss(x,y,out NPC active))
            {
                Point pos = Position(active);
                return Plan(active.type,0,"Fight " + Lang.GetNPCNameValue(active.type),pos.X,pos.Y,AgentGoalType.DefeatBoss);
            }
            if (NPC.downedMoonlord)
                return Plan(0,0,"Moon Lord defeated. Continue discovery and optional encounters.",goal:AgentGoalType.ExploreWorld);
            if (NPC.MoonLordCountdown > 0)
                return Plan(NPCID.MoonLordCore,0,"Impending doom: prepare for the natural arrival of Moon Lord (" +
                    (NPC.MoonLordCountdown + 59)/60 + " s).");
            if (NPC.LunarApocalypseIsUp)
                return Plan(NPCID.MoonLordCore,0,"Lunar event active. Locate the next pillar or await the natural finale.",goal:AgentGoalType.ExploreWorld);

            int boss, item; Point target = new Point(-1,-1);
            bool crimson = WorldGen.crimson;
            if (!NPC.downedBoss1) { boss=NPCID.EyeofCthulhu; item=ItemID.SuspiciousLookingEye; }
            else if (!NPC.downedBoss2)
            {
                if (agentPlayer != null && (agentPlayer.ZoneCrimson || agentPlayer.ZoneCorrupt))
                    crimson = agentPlayer.ZoneCrimson;
                boss = crimson ? NPCID.BrainofCthulhu : NPCID.EaterofWorldsHead;
                item = crimson ? ItemID.BloodySpine : ItemID.WormFood;
                target = Marker(WorldPointOfInterestKind.ShadowOrb,x,y);
            }
            else if (!NPC.downedBoss3) { boss=NPCID.SkeletronHead; item=0; }
            else if (!Main.hardMode) { boss=NPCID.WallofFlesh; item=ItemID.GuideVoodooDoll; }
            else if (!NPC.downedMechBoss1) { boss=NPCID.TheDestroyer; item=ItemID.MechanicalWorm; }
            else if (!NPC.downedMechBoss2) { boss=NPCID.Retinazer; item=ItemID.MechanicalEye; }
            else if (!NPC.downedMechBoss3) { boss=NPCID.SkeletronPrime; item=ItemID.MechanicalSkull; }
            else if (!NPC.downedPlantBoss) { boss=NPCID.Plantera; item=0; }
            else if (!NPC.downedGolemBoss) { boss=NPCID.Golem; item=ItemID.LihzahrdPowerCell; }
            // After a failed lunar run the dungeon ritual is a renewable route; never
            // demand a sigil or spawn the core directly. Use an owned sigil if available.
            else if (NPC.downedAncientCultist && character != null && character.CountItem(ItemID.CelestialSigil)>0)
                { boss=NPCID.MoonLordCore; item=ItemID.CelestialSigil; }
            else { boss=NPCID.CultistBoss; item=0; }

            bool canAct = ActivePlayer(agentPlayer) && character != null;
            bool owns = canAct && (item == 0 || character.CountItem(item)>0);
            string requirement = "";
            bool started = false;

            if (boss == NPCID.SkeletronHead)
            {
                int old = NPC.FindFirstNPC(NPCID.OldMan);
                target = old >= 0 ? Position(Main.npc[old]) : new Point(Main.dungeonX,Main.dungeonY);
                requirement = "approach the Old Man at the Dungeon entrance at night";
                if (owns && !Main.dayTime && old >= 0 && Within(agentPlayer,target))
                {
                    NPC.SpawnSkeletron(agentPlayer.whoAmI);
                    started = NPC.AnyNPCs(boss);
                }
            }
            else if (boss == NPCID.WallofFlesh)
            {
                Point lava = Nearby(x,y,LavaAt);
                if (lava.X < 0) lava = Marker(WorldPointOfInterestKind.UnderworldLava,x,y);
                target = lava.X >= 0 ? lava : new Point(x,Math.Min(Main.maxTilesY-25,Main.UnderworldLayer+30));
                requirement = "take a Guide Voodoo Doll to Underworld lava while the Guide is alive";
                if (owns && lava.X >= 0 && y >= Main.UnderworldLayer && Within(agentPlayer,lava) &&
                    NPC.AnyNPCs(NPCID.Guide) && LavaAt(lava.X,lava.Y) && !DollInLava())
                {
                    // Drop exactly one real world item; vanilla lava processing handles
                    // the Guide, spawn position, boss announcement and any mod hooks.
                    int idx = Item.NewItem(agentPlayer.GetSource_FromThis(),lava.X*16,lava.Y*16,0,0,item,1,noBroadcast:true);
                    if (idx >= 0 && idx < Main.maxItems && Main.item[idx].active && Main.item[idx].type == item)
                    {
                        Item doll = Main.item[idx]; doll.Center = lava.ToWorldCoordinates(); doll.velocity = Vector2.Zero;
                        if (Spend(character,agentPlayer,item)) {
                            if (Main.netMode == NetmodeID.Server) NetMessage.SendData(MessageID.SyncItem, number:idx);
                            return Plan(boss,0,"Dropped one Guide Voodoo Doll in Underworld lava; awaiting the vanilla sacrifice.",lava.X,lava.Y);
                        }
                        doll.TurnToAir();
                    }
                }
            }
            else if (boss == NPCID.Plantera)
            {
                target = LiveTileOrMarker(x,y,TileID.PlanteraBulb,WorldPointOfInterestKind.PlanteraBulb);
                requirement = "approach a live Plantera bulb in the Underground Jungle";
                if (owns && Within(agentPlayer,target) && WorldGen.CanKillTile(target.X,target.Y))
                {
                    WorldGen.KillTile(target.X,target.Y);
                    if (Main.netMode == NetmodeID.Server) NetMessage.SendTileSquare(-1,target.X,target.Y,5);
                    started = NPC.AnyNPCs(boss);
                }
            }
            else if (boss == NPCID.Golem)
            {
                Point altar = LiveTileOrMarker(x,y,TileID.LihzahrdAltar,WorldPointOfInterestKind.TempleAltar);
                Point door = LiveTileOrMarker(x,y,TileID.ClosedDoor,WorldPointOfInterestKind.LockedTempleDoor);
                target = altar;
                requirement = "use a power cell at a Lihzahrd Altar";
                if (canAct && !Within(agentPlayer,altar) && door.X >= 0 && character.CountItem(ItemID.TempleKey)>0)
                {
                    target=door; requirement="unlock the temple entrance with the agent's Temple Key";
                    if (Within(agentPlayer,door) && WorldGen.IsLockedDoor(door.X,door.Y))
                    {
                        WorldGen.UnlockDoor(door.X,door.Y);
                        if (!WorldGen.IsLockedDoor(door.X,door.Y))
                        {
                            Spend(character,agentPlayer,ItemID.TempleKey);
                            if (Main.netMode == NetmodeID.Server) NetMessage.SendTileSquare(-1,door.X,door.Y,5);
                            target=altar;
                        }
                    }
                }
                if (owns && Within(agentPlayer,altar) && NPC.downedPlantBoss)
                    started=SpawnUsingItem(character,agentPlayer,boss,item);
            }
            else if (boss == NPCID.CultistBoss)
            {
                // Players waiting directly on the ritual site prevent the cultists
                // from returning. Wait outside their exclusion area until they arrive.
                int side = Main.dungeonX < Main.maxTilesX/2 ? 1 : -1;
                target = new Point(Math.Clamp(Main.dungeonX + 100*side,10,Main.maxTilesX-10),Main.dungeonY);
                requirement="wait clear of the dungeon entrance for the real cultists; defeat the ritualists";
            }
            else if (boss == NPCID.MoonLordCore)
            {
                requirement="use an owned Celestial Sigil when the lunar event, invasions and bosses are inactive";
                if (owns && !NPC.LunarApocalypseIsUp && NPC.MoonLordCountdown <= 0 &&
                    !NPC.AnyNPCs(NPCID.CultistTablet) && !NPC.AnyDanger())
                {
                    WorldGen.StartImpendingDoom(NPC.ItemMoonlordCountdownTime);
                    if (NPC.MoonLordCountdown>0 && Spend(character,agentPlayer,item))
                        return Plan(boss,0,"Celestial Sigil used. Impending doom has begun.");
                }
            }
            else
            {
                bool zoneOk = boss != NPCID.BrainofCthulhu && boss != NPCID.EaterofWorldsHead ||
                    owns && InEvilBiome(agentPlayer,boss==NPCID.BrainofCthulhu);
                requirement = !zoneOk ? "travel to the matching evil biome" :
                    IsNightSummon(boss) && Main.dayTime ? "wait until night" : "use the agent's own summoning item";
                if (owns && zoneOk && (!IsNightSummon(boss) || !Main.dayTime))
                    started=SpawnUsingItem(character,agentPlayer,boss,item);
            }
            if (started) return Plan(boss,0,"Started " + Lang.GetNPCNameValue(boss) + ".",x,y,AgentGoalType.DefeatBoss);
            return Plan(boss,item,"Next: " + Lang.GetNPCNameValue(boss) + " · " +
                (item>0 && !owns ? "acquire " + Lang.GetItemNameValue(item) + "; " : "") + requirement,
                target.X,target.Y,item>0 ? AgentGoalType.PrepareForBoss : AgentGoalType.FindStructure);
        }

        private static bool DollInLava()
        {
            foreach (Item d in Main.item)
                if (d != null && d.active && d.type==ItemID.GuideVoodooDoll) {
                    Point p=d.Center.ToTileCoordinates(); if (LavaAt(p.X,p.Y)) return true;
                }
            return false;
        }

        private static bool SpawnUsingItem(AgentCharacter character,Player agentPlayer,int boss,int item)
        {
            if (!ActivePlayer(agentPlayer) || character.CountItem(item)<=0 || NPC.AnyNPCs(boss)) return false;
            if (boss == NPCID.Retinazer) {
                if (NPC.AnyNPCs(NPCID.Spazmatism)) return false;
                int free=0; for (int i=0;i<Main.maxNPCs;i++) if (!Main.npc[i].active) free++;
                if (free<2) return false;
            }
            NPC.SpawnOnPlayer(agentPlayer.whoAmI,boss);
            if (!NPC.AnyNPCs(boss)) return false;
            if (boss==NPCID.Retinazer && !NPC.AnyNPCs(NPCID.Spazmatism))
                NPC.SpawnOnPlayer(agentPlayer.whoAmI,NPCID.Spazmatism);
            return Spend(character,agentPlayer,item);
        }
    }
}
