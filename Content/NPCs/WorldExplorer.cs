using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace OriaAI.Content.NPCs
{
    /// <summary>
    /// First playable OriaAI agent.
    ///
    /// This is deliberately an exploration-only prototype: it patrols safe,
    /// walkable terrain, turns around at ledges, and hops over small obstacles.
    /// It does not use external AI services or player controls.
    /// </summary>
    public sealed class WorldExplorer : ModNPC
    {
        private const float WalkSpeed = 1.35f;
        private const float JumpSpeed = 5.2f;
        private const int MinDecisionTime = 180;
        private const int MaxDecisionTime = 420;

        // Reuse Terraria's Guide sprite so the first prototype needs no binary assets.
        public override string Texture => $"Terraria/Images/NPC_{NPCID.Guide}";

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = Main.npcFrameCount[NPCID.Guide];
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

        /// <summary>Persist this explorer as part of the world save.</summary>
        public override bool NeedSaving() => true;

        /// <summary>Do not let distance from the player despawn a saved explorer.</summary>
        public override bool CheckActive() => false;

        public override void AI()
        {
            // The server owns agent decisions. Clients receive the NPC state through tModLoader sync.
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            RunExplorationBrain();
        }

        private void RunExplorationBrain()
        {
            int direction = NPC.ai[1] == 0f ? (NPC.direction == 0 ? 1 : NPC.direction) : Math.Sign(NPC.ai[1]);

            if (NPC.ai[3] <= 0f)
                NPC.ai[3] = Main.rand.Next(MinDecisionTime, MaxDecisionTime);

            NPC.ai[0]++;

            // Periodically choose a new direction so the explorer does not patrol
            // in one direction forever when the terrain is flat.
            if (NPC.ai[0] >= NPC.ai[3])
            {
                NPC.ai[0] = 0f;
                NPC.ai[3] = Main.rand.Next(MinDecisionTime, MaxDecisionTime);
                direction = Main.rand.NextBool() ? 1 : -1;
                NPC.ai[2]++;
                NPC.netUpdate = true;
            }

            bool grounded = NPC.collideY || Math.Abs(NPC.velocity.Y) < 0.01f;

            // If a wall is directly ahead, try a small hop.
            if (grounded && HasWallAhead(direction))
            {
                NPC.velocity.Y = -JumpSpeed;
            }
            // Avoid walking off a ledge. Later navigation work will replace this
            // local probe with route planning through caves and biomes.
            else if (grounded && !HasGroundAhead(direction))
            {
                direction *= -1;
                NPC.ai[0] = 0f;
                NPC.netUpdate = true;
            }

            // Recover from a corner or an obstacle that could not be jumped.
            if (NPC.collideX && grounded)
            {
                direction *= -1;
                NPC.velocity.Y = -JumpSpeed;
                NPC.netUpdate = true;
            }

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
            tag["walkSegments"] = (int)NPC.ai[2];
            tag["nextDecision"] = (int)NPC.ai[3];
        }

        public override void LoadData(TagCompound tag)
        {
            if (tag.ContainsKey("direction"))
                NPC.ai[1] = tag.GetInt("direction");

            if (tag.ContainsKey("decisionTimer"))
                NPC.ai[0] = tag.GetInt("decisionTimer");

            if (tag.ContainsKey("walkSegments"))
                NPC.ai[2] = tag.GetInt("walkSegments");

            if (tag.ContainsKey("nextDecision"))
                NPC.ai[3] = tag.GetInt("nextDecision");

            NPC.direction = NPC.ai[1] < 0f ? -1 : 1;
            NPC.spriteDirection = NPC.direction;
        }
    }
}
