using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.Xna.Framework;
using OriaAI.Content.Systems;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace OriaAI.Content.NPCs
{
    /// <summary>
    /// Autonomous explorer with a persistent field stock.
    /// It can collect nearby dropped building materials and common ores,
    /// but it does not yet mine tiles or craft items by itself.
    /// </summary>
    public sealed class WorldExplorer : ModNPC
    {
        private const float WalkSpeed = 1.35f;
        private const float JumpSpeed = 5.2f;
        private const int MinDecisionTime = 180;
        private const int MaxDecisionTime = 420;
        private const int RegionWidth = 80;
        private const int RegionHeight = 60;
        private const float ResourceSearchRange = 480f;
        private const float ResourceSearchVerticalRange = 150f;
        private const int ResourceSearchInterval = 12;

        private static readonly int[] ResourceItemTypes =
        {
            ItemID.Wood,
            ItemID.DirtBlock,
            ItemID.StoneBlock,
            ItemID.CopperOre,
            ItemID.TinOre,
            ItemID.IronOre,
            ItemID.LeadOre,
            ItemID.SilverOre,
            ItemID.TungstenOre,
            ItemID.GoldOre,
            ItemID.PlatinumOre
        };

        private readonly HashSet<int> _knownTerrainTypes = new HashSet<int>();
        private readonly HashSet<int> _visitedRegions = new HashSet<int>();
        private readonly Dictionary<int, int> _carriedResources = new Dictionary<int, int>();
        private Vector2 _lastPosition;
        private bool _hasLastPosition;
        private float _distanceTravelled;
        private int _memoryScanTimer;
        private int _stuckTimer;
        private int _resourceSearchTimer;
        private int _resourceSearchDirection;

        public int TerrainTypesDiscovered => _knownTerrainTypes.Count;
        public int VisitedRegions => _visitedRegions.Count;
        public int DistanceTravelledTiles => (int)(_distanceTravelled / 16f);
        public int DirectionChanges => (int)NPC.ai[2];

        public int CarriedResourceTotal
        {
            get
            {
                int total = 0;
                foreach (int amount in _carriedResources.Values)
                    total += amount;

                return total;
            }
        }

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
            CollectNearbyResourceDrops();
            RunExplorationBrain();
        }

        private static bool IsResourceItem(int itemType)
        {
            for (int i = 0; i < ResourceItemTypes.Length; i++)
            {
                if (ResourceItemTypes[i] == itemType)
                    return true;
            }

            return false;
        }

        private void CollectNearbyResourceDrops()
        {
            Rectangle hitbox = NPC.Hitbox;

            // This follows the tModLoader NPC pickup pattern. Only a small,
            // explicit list of common materials is stored; weapons, coins,
            // equipment, and player-specific loot are left alone.
            foreach (Item item in Main.item)
            {
                if (!item.active || item.beingGrabbed || !IsResourceItem(item.type) || !hitbox.Intersects(item.Hitbox))
                    continue;

                int current = _carriedResources.TryGetValue(item.type, out int stored) ? stored : 0;
                _carriedResources[item.type] = Math.Min(9999, current + item.stack);

                item.active = false;
                NetMessage.SendData(MessageID.SyncItem, number: item.whoAmI);
                NPC.netUpdate = true;
            }
        }

        private int FindNearbyResourceDropDirection()
        {
            float bestDistanceSquared = ResourceSearchRange * ResourceSearchRange;
            int direction = 0;

            foreach (Item item in Main.item)
            {
                if (!item.active || item.beingGrabbed || !IsResourceItem(item.type))
                    continue;

                float verticalDistance = Math.Abs(item.Center.Y - NPC.Center.Y);
                if (verticalDistance > ResourceSearchVerticalRange)
                    continue;

                float distanceSquared = Vector2.DistanceSquared(item.Center, NPC.Center);
                if (distanceSquared >= bestDistanceSquared)
                    continue;

                bestDistanceSquared = distanceSquared;
                direction = item.Center.X >= NPC.Center.X ? 1 : -1;
            }

            return direction;
        }

        private void UpdateResourceTarget()
        {
            if (_resourceSearchTimer > 0)
            {
                _resourceSearchTimer--;
                return;
            }

            _resourceSearchTimer = ResourceSearchInterval;
            _resourceSearchDirection = FindNearbyResourceDropDirection();
        }

        public string GetStoredResourceSummary()
        {
            var summary = new StringBuilder();
            int shown = 0;

            for (int i = 0; i < ResourceItemTypes.Length; i++)
            {
                int itemType = ResourceItemTypes[i];
                if (!_carriedResources.TryGetValue(itemType, out int amount) || amount <= 0)
                    continue;

                if (shown > 0)
                    summary.Append(", ");

                summary.Append(Lang.GetItemNameValue(itemType));
                summary.Append(" x");
                summary.Append(amount);
                shown++;

                if (shown >= 3)
                    break;
            }

            if (shown == 0)
                return "empty";

            if (CarriedResourceTotal > GetShownResourceTotal(3))
                summary.Append(", ...");

            return summary.ToString();
        }

        private int GetShownResourceTotal(int maxTypes)
        {
            int total = 0;
            int shown = 0;

            for (int i = 0; i < ResourceItemTypes.Length && shown < maxTypes; i++)
            {
                if (_carriedResources.TryGetValue(ResourceItemTypes[i], out int amount) && amount > 0)
                {
                    total += amount;
                    shown++;
                }
            }

            return total;
        }

        public int TransferStoredResourcesTo(Player player)
        {
            if (player == null || !player.active || _carriedResources.Count == 0)
                return 0;

            int transferred = 0;
            foreach (KeyValuePair<int, int> resource in _carriedResources)
            {
                if (resource.Value <= 0)
                    continue;

                player.QuickSpawnItem(player.GetSource_FromThis(), resource.Key, resource.Value);
                transferred += resource.Value;
            }

            _carriedResources.Clear();
            NPC.netUpdate = true;
            return transferred;
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write((byte)_carriedResources.Count);
            foreach (KeyValuePair<int, int> resource in _carriedResources)
            {
                writer.Write(resource.Key);
                writer.Write(resource.Value);
            }
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            _carriedResources.Clear();
            int count = reader.ReadByte();

            for (int i = 0; i < count; i++)
            {
                int itemType = reader.ReadInt32();
                int amount = reader.ReadInt32();
                if (IsResourceItem(itemType) && amount > 0)
                    _carriedResources[itemType] = Math.Min(9999, amount);
            }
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
            UpdateResourceTarget();

            int direction = NPC.ai[1] == 0f
                ? (NPC.direction == 0 ? 1 : NPC.direction)
                : Math.Sign(NPC.ai[1]);

            if (_resourceSearchDirection != 0)
            {
                // Prefer a nearby loose material drop over continuing a random patrol.
                direction = _resourceSearchDirection;
                NPC.ai[0] = 0f;
            }
            else
            {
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

            if (_carriedResources.Count > 0)
            {
                var stock = new List<int>();
                foreach (KeyValuePair<int, int> resource in _carriedResources)
                {
                    stock.Add(resource.Key);
                    stock.Add(resource.Value);
                }

                tag["resourceStock"] = stock;
            }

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

            if (tag.ContainsKey("resourceStock"))
            {
                IList<int> stock = tag.GetList<int>("resourceStock");
                for (int i = 0; i + 1 < stock.Count; i += 2)
                {
                    int itemType = stock[i];
                    int amount = stock[i + 1];
                    if (IsResourceItem(itemType) && amount > 0)
                        _carriedResources[itemType] = Math.Min(9999, amount);
                }
            }

            NPC.direction = NPC.ai[1] < 0f ? -1 : 1;
            NPC.spriteDirection = NPC.direction;
            _hasLastPosition = false;
        }
    }
}
