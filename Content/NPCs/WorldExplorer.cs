using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace OriaAI.Content.NPCs
{
    /// <summary>
    /// First autonomous inhabitant of the world.
    /// The behaviour is intentionally algorithmic: no external AI or cloud service.
    /// </summary>
    public sealed class WorldExplorer : ModNPC
    {
        private const float WalkSpeed = 1.35f;
        private const float JumpSpeed = 5.2f;
        private const int MinDecisionTime = 180;
        private const int MaxDecisionTime = 420;

        private readonly HashSet<int> _knownTerrainTypes = new HashSet<int>();
        private Vector2 _lastPosition;
        private bool _hasLastPosition;
        private float _distanceTravelled;
        private int _memoryScanTimer;

        public int TerrainTypesDiscovered => _knownTerrainTypes.Count;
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
                direction = Main.rand.NextBool() ? 1 : -1;
                NPC.ai[2]++;
                NPC.netUpdate = true;
            }

            Vector2 feetProbe = NPC.position + new Vector2(2f, NPC.height);
            bool grounded = NPC.collideY || Collision.SolidCollision(feetProbe, NPC.width - 4, 4);

            if (grounded)
            {
                if (!HasGroundAhead(direction))
                {
                    direction *= -1;
                    NPC.ai[0] = 0f;
                    NPC.netUpdate = true;
                }
                else if (HasWallAhead(direction) || NPC.collideX)
                {
                    NPC.velocity.Y = -JumpSpeed;
                }
            }

            if (NPC.collideX && !grounded)
                NPC.velocity.Y = Math.Min(NPC.velocity.Y, -1.5f);

            NPC.direction = direction;
            NPC.spriteDirection = direction;
            NPC.ai[1] = direction;
            NPC.velocity.X = direction * WalkSpeed;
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

            NPC.direction = NPC.ai[1] < 0f ? -1 : 1;
            NPC.spriteDirection = NPC.direction;
            _hasLastPosition = false;
        }
    }
}
