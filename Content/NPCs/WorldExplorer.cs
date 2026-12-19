using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using OriaAI.Content.Systems;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace OriaAI.Content.NPCs
{
    /// <summary>
    /// First autonomous inhabitant of the world.
    /// The behaviour is algorithmic and works without external AI services.
    /// </summary>
    public sealed class WorldExplorer : ModNPC
    {
        private const float WalkSpeed = 1.35f;
        private const float JumpSpeed = 5.2f;
        private const int MinDecisionTime = 180;
        private const int MaxDecisionTime = 420;
        private const int RegionWidth = 80;
        private const int RegionHeight = 60;

        private readonly HashSet<int> _knownTerrainTypes = new HashSet<int>();
        private readonly HashSet<int> _visitedRegions = new HashSet<int>();
        private Vector2 _lastPosition;
        private bool _hasLastPosition;
        private float _distanceTravelled;
        private int _memoryScanTimer;
        private int _stuckTimer;

        public int TerrainTypesDiscovered => _knownTerrainTypes.Count;
        public int VisitedRegions => _visitedRegions.Count;
        public int DistanceTravelledTiles => (int)(_distanceTravelled / 16f);
        public int DirectionChanges => (int)NPC.ai[2];

        // Reuse a built-in sprite so the mod has no binary art dependency.
        public override string Texture => $"Terraria/Images/NPC_{NPCID.Guide}";

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = Main.npcFrameCount[NPCID.Guide];
            NPCID.Sets.SpawnsWithCustomName[Type] = true;
        }

        public override void SetDefaults()
        {
            NPC.width = 18;
            NPC.height = 40;
            NPC.damage = 0;
            NPC.defense = 0;
            NPC.lifeMax = 100;
            NPC.friendly = true;
            NPC.dontTakeDamage = true;
            NPC.knockBackResist = 0f;
            NPC.aiStyle = -1;
            NPC.noGravity = false;
            NPC.noTileCollide = false;
            NPC.value = 0f;
            NPC.npcSlots = 0f;
            NPC.netAlways = true;
        }

        // A saved explorer is kept in the world rather than despawning at a distance.
        public override bool NeedSaving() => true;
        public override bool CheckActive() => false;

        public override void AI()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            if (WorldExplorerManager.IsPaused)
            {
                NPC.velocity = Vector2.Zero;
                return;
            }

            RecordExploration();
            RunExplorationBrain();
        }

        private void RecordExploration()
        {
            if (_hasLastPosition)
                _distanceTravelled += Vector2.Distance(NPC.Center, _lastPosition);

            _lastPosition = NPC.Center;
            _hasLastPosition = true;

            _memoryScanTimer++;
            if (_memoryScanTimer < 24)
                return;

            _memoryScanTimer = 0;

            int tileX = Math.Max(0, Math.Min(Main.maxTilesX - 1, (int)(NPC.Center.X / 16f)));
            int tileY = Math.Max(0, Math.Min(Main.maxTilesY - 1, (int)((NPC.position.Y + NPC.height + 4f) / 16f)));

            // Store a coarse world region so the agent can avoid repeatedly choosing
            // directions it has already surveyed.
            int regionX = tileX / RegionWidth;
            int regionY = tileY / RegionHeight;
            _visitedRegions.Add(regionX + regionY * 10000);

            // Remember the surface material underfoot and nearby ground.
            for (int offset = -2; offset <= 2; offset += 2)
            {
                int sampleX = Math.Max(0, Math.Min(Main.maxTilesX - 1, tileX + offset));
                Tile tile = Framing.GetTileSafely(sampleX, tileY);
                if (tile.HasTile)
                    _knownTerrainTypes.Add(tile.TileType);
            }
        }

        private void RunExplorationBrain()
        {
            int direction = NPC.ai[1] == 0f
                ? (NPC.direction == 0 ? 1 : NPC.direction)
                : Math.Sign(NPC.ai[1]);

            if (NPC.ai[3] <= 0f)
                NPC.ai[3] = Main.rand.Next(MinDecisionTime, MaxDecisionTime);

            NPC.ai[0]++;

            if (NPC.ai[0] >= NPC.ai[3])
            {
                NPC.ai[0] = 0f;
                NPC.ai[3] = Main.rand.Next(MinDecisionTime, MaxDecisionTime);
                direction = ChooseLessExploredDirection(direction);
                NPC.ai[2]++;
                NPC.netUpdate = true;
            }

            Vector2 feetProbe = NPC.position + new Vector2(2f, NPC.height);
            bool grounded = NPC.collideY || Collision.SolidCollision(feetProbe, NPC.width - 4, 4);

            if (NPC.collideX)
                _stuckTimer++;
            else
                _stuckTimer = 0;

            if (_stuckTimer >= 45)
            {
                direction *= -1;
                NPC.velocity.Y = -JumpSpeed;
                _stuckTimer = 0;
                NPC.ai[0] = 0f;
                NPC.netUpdate = true;
            }
            else if (grounded)
            {
                if (!HasGroundAhead(direction))
                {
                    direction *= -1;
                    NPC.ai[0] = 0f;
                    NPC.netUpdate = true;
                }
                else if (HasWallAhead(direction))
                {
                    NPC.velocity.Y = -JumpSpeed;
                }
            }

            NPC.direction = direction;
            NPC.spriteDirection = direction;
            NPC.ai[1] = direction;
            NPC.velocity.X = direction * WalkSpeed;
        }

        private int CountKnownRegionsAhead(int direction)
        {
            int currentTileX = Math.Max(0, Math.Min(Main.maxTilesX - 1, (int)(NPC.Center.X / 16f)));
            int currentTileY = Math.Max(0, Math.Min(Main.maxTilesY - 1, (int)(NPC.Center.Y / 16f)));
            int regionY = currentTileY / RegionHeight;
            int visited = 0;

            for (int step = 1; step <= 3; step++)
            {
                int probeX = currentTileX + direction * step * RegionWidth;
                if (probeX < 0 || probeX >= Main.maxTilesX)
                    visited += 2;
                else
                {
                    int regionX = probeX / RegionWidth;
                    if (_visitedRegions.Contains(regionX + regionY * 10000))
                        visited++;
                }
            }

            return visited;
        }

        private int ChooseLessExploredDirection(int currentDirection)
        {
            int ahead = CountKnownRegionsAhead(currentDirection);
            int behind = CountKnownRegionsAhead(-currentDirection);

            if (ahead > behind)
                return -currentDirection;

            if (ahead < behind)
                return currentDirection;

            return Main.rand.NextBool() ? currentDirection : -currentDirection;
        }

        private bool HasWallAhead(int direction)
        {
            Vector2 probe = NPC.position + new Vector2(
                direction > 0 ? NPC.width + 2f : -6f,
                5f
            );

            return Collision.SolidCollision(probe, 4, NPC.height - 10);
        }

        private bool HasGroundAhead(int direction)
        {
            Vector2 probe = NPC.position + new Vector2(
                direction > 0 ? NPC.width + 1f : -7f,
                NPC.height + 2f
            );

            return Collision.SolidCollision(probe, 6, 8);
        }

        public override void FindFrame(int frameHeight)
        {
            int frameCount = Main.npcFrameCount[Type];
            if (frameCount <= 0)
            {
                NPC.frame.Y = 0;
                return;
            }

            if (Math.Abs(NPC.velocity.X) > 0.1f)
            {
                NPC.frameCounter += 0.25;
                int frame = (int)(NPC.frameCounter % frameCount);
                NPC.frame.Y = frame * frameHeight;
            }
            else
            {
                NPC.frameCounter = 0;
                NPC.frame.Y = 0;
            }
        }

        public override void SaveData(TagCompound tag)
        {
            tag["direction"] = NPC.direction;
            tag["decisionTimer"] = (int)NPC.ai[0];
            tag["routeChanges"] = (int)NPC.ai[2];
            tag["nextDecision"] = (int)NPC.ai[3];
            tag["distanceTravelled"] = _distanceTravelled;
            tag["knownTerrainTypes"] = string.Join(",", _knownTerrainTypes);
            tag["visitedRegions"] = string.Join(",", _visitedRegions);

            if (!string.IsNullOrWhiteSpace(NPC.GivenName))
                tag["agentName"] = NPC.GivenName;
        }

        public override void LoadData(TagCompound tag)
        {
            if (tag.ContainsKey("direction"))
                NPC.ai[1] = tag.GetInt("direction");

            if (tag.ContainsKey("decisionTimer"))
                NPC.ai[0] = tag.GetInt("decisionTimer");

            if (tag.ContainsKey("routeChanges"))
                NPC.ai[2] = tag.GetInt("routeChanges");

            if (tag.ContainsKey("nextDecision"))
                NPC.ai[3] = tag.GetInt("nextDecision");

            if (tag.ContainsKey("distanceTravelled"))
                _distanceTravelled = tag.GetFloat("distanceTravelled");

            if (tag.ContainsKey("agentName"))
                NPC.GivenName = tag.GetString("agentName");

            if (tag.ContainsKey("knownTerrainTypes"))
            {
                string saved = tag.GetString("knownTerrainTypes");
                foreach (string value in saved.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (int.TryParse(value, out int tileType))
                        _knownTerrainTypes.Add(tileType);
                }
            }

            if (tag.ContainsKey("visitedRegions"))
            {
                string saved = tag.GetString("visitedRegions");
                foreach (string value in saved.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (int.TryParse(value, out int region))
                        _visitedRegions.Add(region);
                }
            }

            NPC.direction = NPC.ai[1] < 0f ? -1 : 1;
            NPC.spriteDirection = NPC.direction;
            _hasLastPosition = false;
        }
    }
}
