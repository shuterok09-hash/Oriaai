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
    /// Autonomous explorer that surveys cave entrances, descends through safe
    /// openings, tunnels through basic stone/dirt, mines common ore tiles and
    /// stores the resulting world drops in a persistent field stock.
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
        private const int CaveTargetSearchInterval = 45;
        private const int OreTargetSearchInterval = 45;
        private const int CaveSearchRangeX = 28;
        private const int CaveSearchRangeY = 16;
        private const int MaxSafeDropDepth = 36;
        private const int DirtMiningTicks = 36;
        private const int StoneMiningTicks = 58;
        private const int OreMiningTicks = 66;
        private const int ReturnCargoThreshold = 120;
        private const int MaxRouteCheckpoints = 256;
        private const int RouteCheckpointDistance = 112;
        private const int ExpeditionRestTicks = 180;
        private const int MaxReturnTicks = 5400;
        private const byte ExploringState = 0;
        private const byte ReturningState = 1;
        private const byte RestingState = 2;

        private static readonly string[] PickaxeNames =
        {
            "Copper Pickaxe", "Iron Pickaxe", "Gold Pickaxe", "Molten Pickaxe",
            "Cobalt Pickaxe", "Mythril Pickaxe", "Adamantite Pickaxe", "Chlorophyte Pickaxe"
        };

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
            ItemID.PlatinumOre,
            ItemID.DemoniteOre,
            ItemID.CrimtaneOre,
            ItemID.Hellstone,
            ItemID.CobaltOre,
            ItemID.PalladiumOre,
            ItemID.MythrilOre,
            ItemID.OrichalcumOre,
            ItemID.AdamantiteOre,
            ItemID.TitaniumOre,
            ItemID.ChlorophyteOre,
            ItemID.EbonstoneBlock,
            ItemID.CrimstoneBlock
        };

        private readonly HashSet<int> _knownTerrainTypes = new HashSet<int>();
        private readonly HashSet<int> _visitedRegions = new HashSet<int>();
        private readonly Dictionary<int, int> _carriedResources = new Dictionary<int, int>();
        private readonly List<Point> _routeCheckpoints = new List<Point>();
        private Vector2 _homePosition;
        private Vector2 _lastRoutePosition;
        private Vector2 _lastReturnPosition;
        private bool _hasHomePosition;
        private byte _expeditionState = ExploringState;
        private int _routeTargetIndex = -1;
        private int _restTimer;
        private int _expeditionTicks;
        private int _returnTicks;
        private int _returnStuckTimer;
        private int _pickaxeTier;
        private Vector2 _lastPosition;
        private bool _hasLastPosition;
        private float _distanceTravelled;
        private int _memoryScanTimer;
        private int _stuckTimer;
        private int _resourceSearchTimer;
        private int _resourceSearchDirection;
        private int _caveSearchTimer;
        private int _caveTargetDirection;
        private int _oreSearchTimer;
        private int _oreTargetDirection;
        private int _mineTargetX = -1;
        private int _mineTargetY = -1;
        private int _mineProgress;
        private int _mineRequiredTicks;
        private int _tilesMined;
        private int _oresMined;

        public int TerrainTypesDiscovered => _knownTerrainTypes.Count;
        public int VisitedRegions => _visitedRegions.Count;
        public int DistanceTravelledTiles => (int)(_distanceTravelled / 16f);
        public int DirectionChanges => (int)NPC.ai[2];
        public int TilesMined => _tilesMined;
        public int OresMined => _oresMined;
        public int PickaxeTier => _pickaxeTier;
        public string PickaxeName => PickaxeNames[Math.Max(0, Math.Min(_pickaxeTier, PickaxeNames.Length - 1))];
        public int DepthTiles => Math.Max(0, (int)(NPC.Center.Y / 16f - Main.worldSurface));
        public bool IsUnderground => NPC.Center.Y / 16f > Main.worldSurface + 8.0;
        public string CurrentActivity
        {
            get
            {
                if (_expeditionState == ReturningState) return "Returning to base";
                if (_expeditionState == RestingState) return "Unloading / preparing";
                if (_mineProgress > 0) return "Mining";
                return IsUnderground ? "Cave exploring" : "Surface scouting";
            }
        }

        public void InitializeHome(Vector2 homePosition)
        {
            _homePosition = homePosition;
            _hasHomePosition = true;
            _lastRoutePosition = homePosition;
            _routeCheckpoints.Clear();
            _routeCheckpoints.Add(new Point((int)(homePosition.X / 16f), (int)(homePosition.Y / 16f)));
            _expeditionState = ExploringState;
            _expeditionTicks = 0;
            _routeTargetIndex = -1;
            NPC.netUpdate = true;
        }

        public int TransferStoredResourcesToWarehouse(IDictionary<int, int> warehouse)
        {
            if (warehouse == null || _carriedResources.Count == 0)
                return 0;

            int transferred = 0;
            foreach (KeyValuePair<int, int> resource in _carriedResources)
            {
                if (resource.Value <= 0)
                    continue;

                int current = warehouse.TryGetValue(resource.Key, out int stored) ? stored : 0;
                int accepted = Math.Min(resource.Value, 999999 - current);
                if (accepted <= 0)
                    continue;

                warehouse[resource.Key] = current + accepted;
                transferred += accepted;
            }

            _carriedResources.Clear();
            NPC.netUpdate = true;
            return transferred;
        }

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
            NPC.lavaImmune = true;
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
            UpdatePickaxeTier();

            if (!_hasHomePosition)
                InitializeHome(NPC.Center);

            if (_expeditionState == RestingState)
            {
                NPC.velocity.X = 0f;
                NPC.velocity.Y = 0f;
                _restTimer--;
                if (_restTimer <= 0)
                    BeginNewExpedition();
                return;
            }

            if (_expeditionState == ReturningState)
            {
                RunReturnBrain();
                return;
            }

            RecordRouteCheckpoint();
            _expeditionTicks++;

            if (ShouldReturnToBase())
                BeginReturn();

            if (_expeditionState == ReturningState)
                RunReturnBrain();
            else
                RunExplorationBrain();
        }

        public static bool IsResourceItemType(int itemType)
        {
            for (int i = 0; i < ResourceItemTypes.Length; i++)
            {
                if (ResourceItemTypes[i] == itemType)
                    return true;
            }

            return false;
        }


        private static int GetOreItemForTile(ushort tileType)
        {
            if (tileType == TileID.Copper) return ItemID.CopperOre;
            if (tileType == TileID.Tin) return ItemID.TinOre;
            if (tileType == TileID.Iron) return ItemID.IronOre;
            if (tileType == TileID.Lead) return ItemID.LeadOre;
            if (tileType == TileID.Silver) return ItemID.SilverOre;
            if (tileType == TileID.Tungsten) return ItemID.TungstenOre;
            if (tileType == TileID.Gold) return ItemID.GoldOre;
            if (tileType == TileID.Platinum) return ItemID.PlatinumOre;
            if (tileType == TileID.Demonite) return ItemID.DemoniteOre;
            if (tileType == TileID.Crimtane) return ItemID.CrimtaneOre;
            if (tileType == TileID.Hellstone) return ItemID.Hellstone;
            if (tileType == TileID.Cobalt) return ItemID.CobaltOre;
            if (tileType == TileID.Palladium) return ItemID.PalladiumOre;
            if (tileType == TileID.Mythril) return ItemID.MythrilOre;
            if (tileType == TileID.Orichalcum) return ItemID.OrichalcumOre;
            if (tileType == TileID.Adamantite) return ItemID.AdamantiteOre;
            if (tileType == TileID.Titanium) return ItemID.TitaniumOre;
            if (tileType == TileID.Chlorophyte) return ItemID.ChlorophyteOre;
            return 0;
        }

        private static int GetRequiredPickaxeTier(ushort tileType)
        {
            if (tileType == TileID.Copper || tileType == TileID.Tin) return 0;
            if (tileType == TileID.Iron || tileType == TileID.Lead) return 1;
            if (tileType == TileID.Silver || tileType == TileID.Tungsten) return 2;
            if (tileType == TileID.Gold || tileType == TileID.Platinum ||
                tileType == TileID.Demonite || tileType == TileID.Crimtane ||
                tileType == TileID.Hellstone || tileType == TileID.Ebonstone ||
                tileType == TileID.Crimstone) return 3;
            if (tileType == TileID.Cobalt || tileType == TileID.Palladium) return 4;
            if (tileType == TileID.Mythril || tileType == TileID.Orichalcum) return 5;
            if (tileType == TileID.Adamantite || tileType == TileID.Titanium) return 6;
            if (tileType == TileID.Chlorophyte) return 7;
            return 0;
        }

        private static bool IsMineableTunnelTile(ushort tileType)
        {
            return tileType == TileID.Dirt || tileType == TileID.Stone ||
                tileType == TileID.Ebonstone || tileType == TileID.Crimstone;
        }

        private void UpdatePickaxeTier()
        {
            int targetTier = 0;
            if (_oresMined >= 12) targetTier = 1;
            if (_oresMined >= 24) targetTier = 2;
            if (_oresMined >= 40) targetTier = 3;

            if (Main.hardMode)
            {
                if (_oresMined >= 60) targetTier = 4;
                if (_oresMined >= 90) targetTier = 5;
                if (_oresMined >= 125) targetTier = 6;
                if (_oresMined >= 165) targetTier = 7;
            }

            if (targetTier > _pickaxeTier)
            {
                _pickaxeTier = targetTier;
                NPC.netUpdate = true;
            }
        }

        private static bool IsSolidSupportTile(int tileX, int tileY)
        {
            if (tileX < 1 || tileX >= Main.maxTilesX - 1 || tileY < 1 || tileY >= Main.maxTilesY - 1)
                return false;

            Tile tile = Framing.GetTileSafely(tileX, tileY);
            return tile.HasTile && (Main.tileSolid[tile.TileType] || Main.tileSolidTop[tile.TileType]);
        }

        private bool HasSafeDropAhead(int direction)
        {
            int centerTileX = (int)(NPC.Center.X / 16f) + direction;
            int feetTileY = (int)((NPC.position.Y + NPC.height + 1f) / 16f);
            return HasSafeDropAt(centerTileX, feetTileY);
        }

        private bool HasSafeDropAt(int centerTileX, int feetTileY)
        {
            if (centerTileX < 3 || centerTileX >= Main.maxTilesX - 3)
                return false;

            for (int drop = 4; drop <= MaxSafeDropDepth; drop++)
            {
                int landingY = feetTileY + drop;
                if (landingY >= Main.maxTilesY - 2 || !IsSolidSupportTile(centerTileX, landingY))
                    continue;

                bool shaftIsClear = true;
                for (int y = feetTileY; y < landingY && shaftIsClear; y++)
                {
                    for (int x = centerTileX - 1; x <= centerTileX + 1; x++)
                    {
                        Tile tile = Framing.GetTileSafely(x, y);
                        if (tile.HasTile && (Main.tileSolid[tile.TileType] || Main.tileSolidTop[tile.TileType]))
                        {
                            shaftIsClear = false;
                            break;
                        }
                    }
                }

                if (shaftIsClear)
                    return true;
            }

            return false;
        }

        private int FindNearbyCaveOpeningDirection()
        {
            if (IsUnderground)
                return 0;

            int originX = (int)(NPC.Center.X / 16f);
            int feetY = (int)((NPC.position.Y + NPC.height + 1f) / 16f);

            for (int distance = 5; distance <= CaveSearchRangeX; distance += 2)
            {
                if (HasSafeDropAt(originX + distance, feetY))
                    return 1;

                if (HasSafeDropAt(originX - distance, feetY))
                    return -1;
            }

            return 0;
        }

        private void UpdateCaveTarget()
        {
            if (_caveSearchTimer > 0)
            {
                _caveSearchTimer--;
                return;
            }

            _caveSearchTimer = CaveTargetSearchInterval;
            _caveTargetDirection = FindNearbyCaveOpeningDirection();
        }

        private int FindNearbyOreDirection()
        {
            if (!IsUnderground)
                return 0;

            int centerX = (int)(NPC.Center.X / 16f);
            int centerY = (int)(NPC.Center.Y / 16f);
            int minX = Math.Max(5, centerX - CaveSearchRangeX);
            int maxX = Math.Min(Main.maxTilesX - 5, centerX + CaveSearchRangeX);
            int minY = Math.Max(5, centerY - CaveSearchRangeY);
            int maxY = Math.Min(Main.maxTilesY - 5, centerY + CaveSearchRangeY);
            int bestScore = int.MaxValue;
            int bestDirection = 0;

            for (int x = minX; x <= maxX; x++)
            {
                if (x == centerX)
                    continue;

                for (int y = minY; y <= maxY; y++)
                {
                    Tile tile = Framing.GetTileSafely(x, y);
                    if (!tile.HasTile || GetOreItemForTile(tile.TileType) == 0 ||
                        GetRequiredPickaxeTier(tile.TileType) > _pickaxeTier)
                        continue;

                    int score = Math.Abs(x - centerX) + Math.Abs(y - centerY) * 2;
                    if (score >= bestScore)
                        continue;

                    bestScore = score;
                    bestDirection = x > centerX ? 1 : -1;
                }
            }

            return bestDirection;
        }

        private void UpdateOreTarget()
        {
            if (_oreSearchTimer > 0)
            {
                _oreSearchTimer--;
                return;
            }

            _oreSearchTimer = OreTargetSearchInterval;
            _oreTargetDirection = FindNearbyOreDirection();
        }

        private bool TryMineAhead(int direction)
        {
            int frontX = direction > 0
                ? (int)((NPC.position.X + NPC.width + 1f) / 16f)
                : (int)((NPC.position.X - 1f) / 16f);
            int topY = (int)(NPC.position.Y / 16f);
            int targetX = frontX;
            int targetY = -1;

            // Prefer a mineable ore. If none is available, clear only approved
            // tunnel blocks that the current pickaxe tier can actually break.
            int[] rowOrder = { topY + 1, topY, topY + 2 };
            foreach (int y in rowOrder)
            {
                if (targetX < 1 || targetX >= Main.maxTilesX - 1 || y < 1 || y >= Main.maxTilesY - 1)
                    continue;

                Tile tile = Framing.GetTileSafely(targetX, y);
                if (!tile.HasTile)
                    continue;

                int oreItem = GetOreItemForTile(tile.TileType);
                bool allowedTile = oreItem > 0 || IsMineableTunnelTile(tile.TileType);
                if (!allowedTile || GetRequiredPickaxeTier(tile.TileType) > _pickaxeTier)
                    continue;

                if (targetY < 0 || oreItem > 0)
                {
                    targetY = y;
                    if (oreItem > 0)
                        break;
                }
            }

            if (targetY < 0)
            {
                _mineTargetX = -1;
                _mineTargetY = -1;
                _mineProgress = 0;
                _mineRequiredTicks = 0;
                return false;
            }

            Tile target = Framing.GetTileSafely(targetX, targetY);
            if (!target.HasTile)
                return false;

            int currentOreItem = GetOreItemForTile(target.TileType);
            if ((currentOreItem == 0 && !IsMineableTunnelTile(target.TileType)) ||
                GetRequiredPickaxeTier(target.TileType) > _pickaxeTier)
                return false;

            if (_mineTargetX != targetX || _mineTargetY != targetY)
            {
                _mineTargetX = targetX;
                _mineTargetY = targetY;
                _mineProgress = 0;
                int requiredTier = GetRequiredPickaxeTier(target.TileType);
                _mineRequiredTicks = currentOreItem > 0
                    ? OreMiningTicks + requiredTier * 12
                    : (target.TileType == TileID.Dirt ? DirtMiningTicks : StoneMiningTicks + requiredTier * 12);
            }

            _mineProgress++;
            NPC.velocity.X = 0f;
            _stuckTimer = 0;

            if (_mineProgress >= _mineRequiredTicks)
            {
                WorldGen.KillTile(targetX, targetY, fail: false, effectOnly: false, noItem: false);
                Tile afterMining = Framing.GetTileSafely(targetX, targetY);

                if (!afterMining.HasTile)
                {
                    _tilesMined++;
                    if (currentOreItem > 0)
                    {
                        _oresMined++;
                        UpdatePickaxeTier();
                    }

                    if (Main.netMode == NetmodeID.Server)
                        NetMessage.SendTileSquare(-1, Math.Max(0, targetX - 1), Math.Max(0, targetY - 1), 3, 3);

                    _resourceSearchTimer = 0;
                    NPC.netUpdate = true;
                }

                _mineTargetX = -1;
                _mineTargetY = -1;
                _mineProgress = 0;
                _mineRequiredTicks = 0;
            }

            return true;
        }

        private void CollectNearbyResourceDrops()
        {
            Rectangle hitbox = NPC.Hitbox;

            // This follows the tModLoader NPC pickup pattern. Only a small,
            // explicit list of common materials is stored; weapons, coins,
            // equipment, and player-specific loot are left alone.
            foreach (Item item in Main.item)
            {
                if (!item.active || item.beingGrabbed || !IsResourceItemType(item.type) || !hitbox.Intersects(item.Hitbox))
                    continue;

                int current = _carriedResources.TryGetValue(item.type, out int stored) ? stored : 0;
                int capacity = 9999 - current;
                if (capacity <= 0)
                    continue;

                int collected = Math.Min(capacity, item.stack);
                _carriedResources[item.type] = current + collected;
                item.stack -= collected;

                if (item.stack <= 0)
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
                if (!item.active || item.beingGrabbed || !IsResourceItemType(item.type))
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

            writer.Write(_tilesMined);
            writer.Write(_oresMined);
            writer.Write(_expeditionState);
            writer.Write(_pickaxeTier);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            _carriedResources.Clear();
            int count = reader.ReadByte();

            for (int i = 0; i < count; i++)
            {
                int itemType = reader.ReadInt32();
                int amount = reader.ReadInt32();
                if (IsResourceItemType(itemType) && amount > 0)
                    _carriedResources[itemType] = Math.Min(9999, amount);
            }

            _tilesMined = Math.Max(0, reader.ReadInt32());
            _oresMined = Math.Max(0, reader.ReadInt32());
            _expeditionState = reader.ReadByte();
            _pickaxeTier = Math.Max(0, Math.Min(PickaxeNames.Length - 1, reader.ReadInt32()));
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

        private bool ShouldReturnToBase()
        {
            if (!_hasHomePosition)
                return false;

            float distanceSquared = Vector2.DistanceSquared(NPC.Center, _homePosition);
            int depthLimit = (int)Math.Max(180.0, Main.rockLayer - Main.worldSurface + 120.0);
            return CarriedResourceTotal >= ReturnCargoThreshold ||
                DepthTiles >= depthLimit ||
                distanceSquared >= 3600f * 3600f ||
                _expeditionTicks >= 10800;
        }

        private void RecordRouteCheckpoint()
        {
            if (!_hasHomePosition)
                return;

            if (_routeCheckpoints.Count == 0)
                _routeCheckpoints.Add(new Point((int)(_homePosition.X / 16f), (int)(_homePosition.Y / 16f)));

            float distanceSquared = Vector2.DistanceSquared(NPC.Center, _lastRoutePosition);
            float verticalDistance = Math.Abs(NPC.Center.Y - _lastRoutePosition.Y);
            if (distanceSquared < RouteCheckpointDistance * RouteCheckpointDistance && verticalDistance < 80f)
                return;

            Point next = new Point((int)(NPC.Center.X / 16f), (int)(NPC.Center.Y / 16f));
            Point last = _routeCheckpoints[_routeCheckpoints.Count - 1];
            if (next != last)
            {
                _routeCheckpoints.Add(next);
                _lastRoutePosition = NPC.Center;
            }

            // Compact long expeditions while preserving the original base and
            // the newest part of the route.
            if (_routeCheckpoints.Count > MaxRouteCheckpoints)
            {
                var compacted = new List<Point>();
                compacted.Add(_routeCheckpoints[0]);
                for (int i = 2; i < _routeCheckpoints.Count - 1; i += 2)
                    compacted.Add(_routeCheckpoints[i]);
                compacted.Add(_routeCheckpoints[_routeCheckpoints.Count - 1]);
                _routeCheckpoints.Clear();
                _routeCheckpoints.AddRange(compacted);
            }
        }

        private void BeginReturn()
        {
            if (_expeditionState == ReturningState || !_hasHomePosition)
                return;

            _expeditionState = ReturningState;
            _routeTargetIndex = _routeCheckpoints.Count - 1;
            _returnTicks = 0;
            _returnStuckTimer = 0;
            _lastReturnPosition = NPC.Center;
            _mineProgress = 0;
            _mineTargetX = -1;
            _resourceSearchDirection = 0;
            _oreTargetDirection = 0;
            _caveTargetDirection = 0;
            NPC.netUpdate = true;
        }

        private void BeginNewExpedition()
        {
            _expeditionState = ExploringState;
            _expeditionTicks = 0;
            _returnTicks = 0;
            _returnStuckTimer = 0;
            _routeTargetIndex = -1;
            _routeCheckpoints.Clear();
            _lastRoutePosition = NPC.Center;
            _routeCheckpoints.Add(new Point((int)(NPC.Center.X / 16f), (int)(NPC.Center.Y / 16f)));
            NPC.netUpdate = true;
        }

        private void CompleteExpedition()
        {
            WorldExplorerManager.DepositExplorerToWarehouse(this);
            _expeditionState = RestingState;
            _restTimer = ExpeditionRestTicks;
            _routeTargetIndex = -1;
            _routeCheckpoints.Clear();
            _expeditionTicks = 0;
            _returnTicks = 0;
            _returnStuckTimer = 0;
            NPC.velocity = Vector2.Zero;
            NPC.netUpdate = true;
        }

        private void RunReturnBrain()
        {
            if (!_hasHomePosition)
            {
                InitializeHome(NPC.Center);
                CompleteExpedition();
                return;
            }

            _returnTicks++;
            if (Vector2.DistanceSquared(NPC.Center, _homePosition) <= 72f * 72f)
            {
                CompleteExpedition();
                return;
            }

            if (_returnTicks >= MaxReturnTicks)
            {
                // A route may become blocked by later world edits. After a long
                // failed return attempt, recover at the saved home instead of
                // leaving a loaded explorer permanently stranded.
                NPC.position = _homePosition - new Vector2(NPC.width * 0.5f, NPC.height * 0.5f);
                NPC.velocity = Vector2.Zero;
                NPC.netUpdate = true;
                CompleteExpedition();
                return;
            }

            Vector2 target = _homePosition;
            if (_routeTargetIndex >= 0 && _routeTargetIndex < _routeCheckpoints.Count)
            {
                Point checkpoint = _routeCheckpoints[_routeTargetIndex];
                target = new Vector2(checkpoint.X * 16f + 8f, checkpoint.Y * 16f + 8f);
            }

            float deltaX = target.X - NPC.Center.X;
            float deltaY = target.Y - NPC.Center.Y;
            if (_routeTargetIndex >= 0 && Math.Abs(deltaX) < 38f && Math.Abs(deltaY) < 54f)
            {
                _routeTargetIndex--;
                return;
            }

            if (_routeTargetIndex < 0 && Vector2.DistanceSquared(NPC.Center, _homePosition) <= 120f * 120f)
            {
                CompleteExpedition();
                return;
            }

            int direction = Math.Abs(deltaX) > 18f ? Math.Sign(deltaX) : (NPC.direction == 0 ? 1 : NPC.direction);
            Vector2 feetProbe = NPC.position + new Vector2(2f, NPC.height);
            bool grounded = NPC.collideY || Collision.SolidCollision(feetProbe, NPC.width - 4, 4);
            bool mining = false;

            if (Vector2.DistanceSquared(NPC.Center, _lastReturnPosition) < 4f)
                _returnStuckTimer++;
            else
            {
                _returnStuckTimer = 0;
                _lastReturnPosition = NPC.Center;
            }

            if (_returnStuckTimer >= 240)
            {
                _returnStuckTimer = 0;
                if (_routeTargetIndex > 0)
                    _routeTargetIndex--;
                else
                {
                    NPC.position = _homePosition - new Vector2(NPC.width * 0.5f, NPC.height * 0.5f);
                    NPC.velocity = Vector2.Zero;
                    NPC.netUpdate = true;
                    CompleteExpedition();
                    return;
                }
            }

            if (grounded)
            {
                bool wallAhead = HasWallAhead(direction);
                if (wallAhead && IsUnderground && TryMineAhead(direction))
                    mining = true;
                else if (wallAhead || (deltaY < -36f && Math.Abs(deltaX) < 120f))
                    NPC.velocity.Y = -JumpSpeed;
                else if (!HasGroundAhead(direction) && deltaY <= 20f)
                    direction *= -1;
            }

            NPC.direction = direction;
            NPC.spriteDirection = direction;
            NPC.velocity.X = mining ? 0f : direction * WalkSpeed * 1.15f;
        }

        private void RunExplorationBrain()
        {
            UpdateResourceTarget();
            UpdateCaveTarget();
            UpdateOreTarget();

            int direction = NPC.ai[1] == 0f
                ? (NPC.direction == 0 ? 1 : NPC.direction)
                : Math.Sign(NPC.ai[1]);

            if (_resourceSearchDirection != 0)
            {
                // Loose materials are collected first so ore and block drops do not
                // remain behind after a successful mining run.
                direction = _resourceSearchDirection;
                NPC.ai[0] = 0f;
            }
            else if (_oreTargetDirection != 0)
            {
                direction = _oreTargetDirection;
                NPC.ai[0] = 0f;
            }
            else if (!IsUnderground && _caveTargetDirection != 0)
            {
                direction = _caveTargetDirection;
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

            bool mining = false;
            if (_stuckTimer >= 45)
            {
                if (grounded && IsUnderground && TryMineAhead(direction))
                {
                    mining = true;
                    _stuckTimer = 0;
                }
                else
                {
                    direction *= -1;
                    NPC.velocity.Y = -JumpSpeed;
                    _stuckTimer = 0;
                    NPC.ai[0] = 0f;
                    NPC.netUpdate = true;
                }
            }
            else if (grounded)
            {
                bool wallAhead = HasWallAhead(direction);
                if (wallAhead && IsUnderground && TryMineAhead(direction))
                {
                    mining = true;
                }
                else if (!HasGroundAhead(direction))
                {
                    // Do not turn away from a real cave shaft. The NPC falls under
                    // Terraria's normal gravity/collision and lands in the cave.
                    if (!HasSafeDropAhead(direction))
                    {
                        direction *= -1;
                        NPC.ai[0] = 0f;
                        NPC.netUpdate = true;
                    }
                }
                else if (wallAhead)
                {
                    NPC.velocity.Y = -JumpSpeed;
                }
            }

            NPC.direction = direction;
            NPC.spriteDirection = direction;
            NPC.ai[1] = direction;
            NPC.velocity.X = mining ? 0f : direction * WalkSpeed;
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
            tag["tilesMined"] = _tilesMined;
            tag["oresMined"] = _oresMined;
            tag["pickaxeTier"] = _pickaxeTier;
            tag["expeditionState"] = (int)_expeditionState;
            tag["routeTargetIndex"] = _routeTargetIndex;
            tag["restTimer"] = _restTimer;
            tag["expeditionTicks"] = _expeditionTicks;
            tag["homeX"] = (int)_homePosition.X;
            tag["homeY"] = (int)_homePosition.Y;
            tag["routeCheckpoints"] = FlattenRoute();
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

        private List<int> FlattenRoute()
        {
            var points = new List<int>(_routeCheckpoints.Count * 2);
            foreach (Point point in _routeCheckpoints)
            {
                points.Add(point.X);
                points.Add(point.Y);
            }
            return points;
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

            if (tag.ContainsKey("tilesMined"))
                _tilesMined = Math.Max(0, tag.GetInt("tilesMined"));

            if (tag.ContainsKey("oresMined"))
                _oresMined = Math.Max(0, tag.GetInt("oresMined"));

            if (tag.ContainsKey("pickaxeTier"))
                _pickaxeTier = Math.Max(0, Math.Min(PickaxeNames.Length - 1, tag.GetInt("pickaxeTier")));

            if (tag.ContainsKey("expeditionState"))
                _expeditionState = (byte)Math.Max(ExploringState, Math.Min(RestingState, tag.GetInt("expeditionState")));

            if (tag.ContainsKey("routeTargetIndex"))
                _routeTargetIndex = tag.GetInt("routeTargetIndex");

            if (tag.ContainsKey("restTimer"))
                _restTimer = Math.Max(0, tag.GetInt("restTimer"));

            if (tag.ContainsKey("expeditionTicks"))
                _expeditionTicks = Math.Max(0, tag.GetInt("expeditionTicks"));

            if (tag.ContainsKey("homeX") && tag.ContainsKey("homeY"))
            {
                _homePosition = new Vector2(tag.GetInt("homeX"), tag.GetInt("homeY"));
                _hasHomePosition = true;
            }

            if (tag.ContainsKey("routeCheckpoints"))
            {
                IList<int> savedRoute = tag.GetList<int>("routeCheckpoints");
                for (int i = 0; i + 1 < savedRoute.Count && _routeCheckpoints.Count < MaxRouteCheckpoints; i += 2)
                    _routeCheckpoints.Add(new Point(savedRoute[i], savedRoute[i + 1]));
            }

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
                    if (IsResourceItemType(itemType) && amount > 0)
                        _carriedResources[itemType] = Math.Min(9999, amount);
                }
            }

            if (!_hasHomePosition)
            {
                _homePosition = NPC.Center;
                _hasHomePosition = true;
            }

            if (_routeCheckpoints.Count == 0)
                _routeCheckpoints.Add(new Point((int)(_homePosition.X / 16f), (int)(_homePosition.Y / 16f)));

            if (_expeditionState == ReturningState)
                _routeTargetIndex = Math.Min(_routeTargetIndex, _routeCheckpoints.Count - 1);

            _lastRoutePosition = NPC.Center;
            _lastReturnPosition = NPC.Center;
            NPC.direction = NPC.ai[1] < 0f ? -1 : 1;
            NPC.spriteDirection = NPC.direction;
            _hasLastPosition = false;
        }
    }
}
