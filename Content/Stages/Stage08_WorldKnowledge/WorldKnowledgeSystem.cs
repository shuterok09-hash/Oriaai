using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using OriaAI.Content.Knowledge;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace OriaAI.Content.Systems
{
    [Flags]
    public enum WorldBiomeFlags
    {
        None = 0,
        Surface = 1,
        Underground = 2,
        Cavern = 4,
        Underworld = 8,
        Desert = 16,
        Snow = 32,
        Jungle = 64,
        GlowingMushroom = 128,
        Corruption = 256,
        Crimson = 512,
        Hallow = 1024,
        Dungeon = 2048,
        JungleTemple = 4096,
        Granite = 8192,
        Marble = 16384,
        SpiderNest = 32768,
        Hive = 65536,
        Ocean = 131072,
        Sky = 262144
    }

    public enum WorldPointOfInterestKind
    {
        Chest = 1,
        Dungeon = 2,
        JungleTemple = 3,
        ShadowOrb = 4,
        DemonAltar = 5,
        SkyIsland = 6,
        CraftingStation = 7,
        PlanteraBulb = 8,
        TempleAltar = 9,
        LockedTempleDoor = 10,
        UnderworldLava = 11
    }

    public struct WorldResourceLocation
    {
        public int X;
        public int Y;
        public int ItemType;

        public WorldResourceLocation(int x, int y, int itemType)
        {
            X = x;
            Y = y;
            ItemType = itemType;
        }
    }

    public struct WorldPointOfInterest
    {
        public WorldPointOfInterestKind Kind;
        public int X;
        public int Y;
        public int Data;

        public WorldPointOfInterest(WorldPointOfInterestKind kind, int x, int y, int data = 0)
        {
            Kind = kind;
            X = x;
            Y = y;
            Data = data;
        }
    }

    /// <summary>
    /// Builds and persists a world-wide coarse map index. The scan is incremental
    /// so large worlds do not freeze in one frame. Resource and structure markers
    /// keep exact tile coordinates; biome and layer coverage is stored per region.
    /// </summary>
    public sealed class WorldKnowledgeSystem : ModSystem
    {
        private const int RegionSize = 64;
        private const int TilesPerTick = 4096;
        private const int MapSchemaVersion = 3;
        private const string ScanCursorTag = "oriaMapScanCursor";
        private const string ScanCompleteTag = "oriaMapScanComplete";

        private static int _worldWidth;
        private static int _worldHeight;
        private static int _regionsWide;
        private static int _regionsHigh;
        private static int _scanCursor;
        private static int _bulbCursor;
        private static bool _scanComplete;
        private static int[] _regionFlags = Array.Empty<int>();
        private static int[] _regionOreCounts = Array.Empty<int>();
        private static readonly List<WorldResourceLocation> OreLocations = new List<WorldResourceLocation>();
        private static readonly List<WorldPointOfInterest> PointsOfInterest = new List<WorldPointOfInterest>();
        private static readonly List<int> ChestLootIndex = new List<int>();
        private static readonly HashSet<long> PointKeys = new HashSet<long>();
        private static readonly HashSet<int> DirtyRegions = new HashSet<int>();
        private static bool _chestsIndexed;
        private static bool _chestsNeedRefresh;
        private static ulong _lastChestRefreshTick;

        public static bool IsScanning => !_scanComplete && _worldWidth > 0 && _worldHeight > 0;
        public static bool IsMapComplete => _scanComplete;
        public static int ScanPercent => _worldWidth <= 0 || _worldHeight <= 0
            ? 0
            : Math.Min(100, (int)((long)_scanCursor * 100L / ((long)_worldWidth * _worldHeight)));
        public static int WorldWidth => _worldWidth;
        public static int WorldHeight => _worldHeight;
        public static int RegionCount => _regionFlags.Length;
        public static int IndexedResourceTileCount => OreLocations.Count;
        public static int PointOfInterestCount => PointsOfInterest.Count;
        public static int IndexedChestLootEntries => ChestLootIndex.Count / 4;

        public static string MapStatus
        {
            get
            {
                if (Main.netMode == NetmodeID.MultiplayerClient)
                    return "World map: indexed on server";
                if (_worldWidth <= 0 || _worldHeight <= 0)
                    return "World map: waiting";
                if (!_scanComplete)
                    return "World map: indexing " + ScanPercent + "% · " + OreLocations.Count + " ore tiles · " + PointsOfInterest.Count + " landmarks";
                return "World map: complete · " + RegionCount + " regions · " + OreLocations.Count + " ore tiles · " + PointsOfInterest.Count + " landmarks";
            }
        }

        public override void OnWorldLoad()
        {
            EnsureMapDimensions();
            if (!_scanComplete && _scanCursor <= 0)
                ResetScan();
            if (!TerrariaKnowledgeCatalog.IsBuilt)
                TerrariaKnowledgeCatalog.Build();
        }

        public override void OnWorldUnload()
        {
            TerrariaKnowledgeCatalog.Clear();
            ResetAll();
        }

        public override void ClearWorld()
        {
            TerrariaKnowledgeCatalog.Clear();
            ResetAll();
        }

        private static void ResetAll()
        {
            _worldWidth = 0;
            _worldHeight = 0;
            _regionsWide = 0;
            _regionsHigh = 0;
            _scanCursor = 0;
            _bulbCursor = 0;
            _scanComplete = false;
            _regionFlags = Array.Empty<int>();
            _regionOreCounts = Array.Empty<int>();
            OreLocations.Clear();
            PointsOfInterest.Clear();
            ChestLootIndex.Clear();
            PointKeys.Clear();
            DirtyRegions.Clear();
            _chestsIndexed = false;
            _chestsNeedRefresh = false;
            _lastChestRefreshTick = 0;
        }

        private static void EnsureMapDimensions()
        {
            if (Main.maxTilesX <= 0 || Main.maxTilesY <= 0)
                return;

            if (_worldWidth == Main.maxTilesX && _worldHeight == Main.maxTilesY &&
                _regionFlags.Length > 0)
                return;

            _worldWidth = Main.maxTilesX;
            _worldHeight = Main.maxTilesY;
            _regionsWide = (_worldWidth + RegionSize - 1) / RegionSize;
            _regionsHigh = (_worldHeight + RegionSize - 1) / RegionSize;
            ResetScan();
        }

        private static void ResetScan()
        {
            int regionCount = Math.Max(0, _regionsWide * _regionsHigh);
            _regionFlags = new int[regionCount];
            _regionOreCounts = new int[regionCount];
            _scanCursor = 0;
            _bulbCursor = 0;
            _scanComplete = false;
            OreLocations.Clear();
            PointsOfInterest.Clear();
            ChestLootIndex.Clear();
            PointKeys.Clear();
            DirtyRegions.Clear();
            _chestsIndexed = false;
        }

        public override void PostUpdateWorld()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            EnsureMapDimensions();
            if (_worldWidth <= 0 || _worldHeight <= 0)
                return;

            if (!TerrariaKnowledgeCatalog.IsBuilt)
                TerrariaKnowledgeCatalog.Build();

            if (_scanComplete)
            {
                ProcessDirtyRegion();
                // Naturally growing bulbs are not player item placements. In the
                // relevant campaign phase amortize a live scan independently of edits.
                if (NPC.downedMechBoss1 && NPC.downedMechBoss2 && NPC.downedMechBoss3 && !NPC.downedPlantBoss)
                {
                    int total=_worldWidth*_worldHeight;
                    for (int n=0;n<512;n++) {
                        int tileIndex=_bulbCursor++; if (_bulbCursor>=total) _bulbCursor=0;
                        int x=tileIndex%_worldWidth, y=tileIndex/_worldWidth;
                        if (y<Main.worldSurface || y>=Main.UnderworldLayer) continue;
                        Tile tile=Framing.GetTileSafely(x,y);
                        if (tile.HasTile && tile.TileType==TileID.PlanteraBulb)
                            AddExactPoint(WorldPointOfInterestKind.PlanteraBulb,x,y);
                    }
                }
                if (_chestsNeedRefresh || Main.GameUpdateCount - _lastChestRefreshTick >= 600)
                    RefreshChests();
                if (Main.GameUpdateCount % 300 == 0)
                    TerrariaKnowledgeCatalog.RefreshWorldProgress();
                return;
            }

            int totalTiles = _worldWidth * _worldHeight;
            int stopAt = Math.Min(totalTiles, _scanCursor + TilesPerTick);
            while (_scanCursor < stopAt)
            {
                int x = _scanCursor % _worldWidth;
                int y = _scanCursor / _worldWidth;
                IndexTile(x, y);
                _scanCursor++;
            }

            if (_scanCursor >= totalTiles)
                CompleteScan();
        }

        private static void IndexTile(int x, int y)
        {
            Tile tile = Framing.GetTileSafely(x, y);
            int regionX = x / RegionSize;
            int regionY = y / RegionSize;
            int regionIndex = regionX + regionY * _regionsWide;

            WorldBiomeFlags flags = WorldBiomeFlags.None;
            if (y < Main.worldSurface)
                flags |= WorldBiomeFlags.Surface;
            else if (y < Main.rockLayer)
                flags |= WorldBiomeFlags.Underground;
            else if (y < Main.UnderworldLayer)
                flags |= WorldBiomeFlags.Cavern;
            else
                flags |= WorldBiomeFlags.Underworld;

            if (x < 380 || x > _worldWidth - 381)
                flags |= WorldBiomeFlags.Ocean;
            if (y < Main.worldSurface * 0.22)
                flags |= WorldBiomeFlags.Sky;

            if (y >= Main.UnderworldLayer && y > 1 && tile.LiquidAmount > 100 &&
                tile.LiquidType == LiquidID.Lava && !WorldGen.SolidTile(x,y) &&
                Framing.GetTileSafely(x,y-1).LiquidAmount == 0)
                AddRegionPoint(WorldPointOfInterestKind.UnderworldLava, regionIndex, x, y);
            if (tile.HasTile)
            {
                ushort type = tile.TileType;
                int oreItemType = GetOreItemForTile(type);

                if (IsCraftingStationTile(type))
                    AddCraftingStationPoint(type, regionIndex, x, y);
                if (type == TileID.LihzahrdAltar)
                    AddExactPoint(WorldPointOfInterestKind.TempleAltar, x, y);
                if (type == TileID.ClosedDoor && WorldGen.IsLockedDoor(x,y))
                    AddExactPoint(WorldPointOfInterestKind.LockedTempleDoor, x, y);
                if (type == TileID.PlanteraBulb)
                    AddExactPoint(WorldPointOfInterestKind.PlanteraBulb, x, y);

                if (type == TileID.Sand || type == TileID.HardenedSand || type == TileID.Sandstone)
                    flags |= WorldBiomeFlags.Desert;
                if (type == TileID.SnowBlock || type == TileID.IceBlock)
                    flags |= WorldBiomeFlags.Snow;
                if (type == TileID.JungleGrass || type == TileID.LihzahrdBrick)
                    flags |= WorldBiomeFlags.Jungle;
                if (type == TileID.MushroomGrass)
                    flags |= WorldBiomeFlags.GlowingMushroom;
                if (type == TileID.CorruptGrass || type == TileID.Ebonstone || type == TileID.CorruptHardenedSand)
                    flags |= WorldBiomeFlags.Corruption;
                if (type == TileID.CrimsonGrass || type == TileID.Crimstone || type == TileID.CrimsonHardenedSand)
                    flags |= WorldBiomeFlags.Crimson;
                if (type == TileID.HallowedGrass || type == TileID.Pearlstone)
                    flags |= WorldBiomeFlags.Hallow;
                if (type == TileID.BlueDungeonBrick || type == TileID.GreenDungeonBrick || type == TileID.PinkDungeonBrick)
                {
                    flags |= WorldBiomeFlags.Dungeon;
                    AddRegionPoint(WorldPointOfInterestKind.Dungeon, regionIndex, x, y);
                }
                if (type == TileID.LihzahrdBrick)
                {
                    flags |= WorldBiomeFlags.JungleTemple;
                    AddRegionPoint(WorldPointOfInterestKind.JungleTemple, regionIndex, x, y);
                }
                if ((type == TileID.Cloud || type == TileID.RainCloud) && y < Main.worldSurface * 0.22)
                    AddRegionPoint(WorldPointOfInterestKind.SkyIsland, regionIndex, x, y);
                if (type == TileID.Granite)
                    flags |= WorldBiomeFlags.Granite;
                if (type == TileID.Marble)
                    flags |= WorldBiomeFlags.Marble;
                if (type == TileID.Hive)
                    flags |= WorldBiomeFlags.Hive;
                if (type == TileID.Ash || type == TileID.Hellstone)
                    flags |= WorldBiomeFlags.Underworld;

                if (oreItemType > ItemID.None)
                {
                    _regionOreCounts[regionIndex]++;
                    OreLocations.Add(new WorldResourceLocation(x, y, oreItemType));
                }

                if (type == TileID.ShadowOrbs)
                    AddExactPoint(WorldPointOfInterestKind.ShadowOrb, x, y);
                else if (type == TileID.DemonAltar)
                    AddExactPoint(WorldPointOfInterestKind.DemonAltar, x, y);
            }

            _regionFlags[regionIndex] |= (int)flags;
        }

        private static void AddRegionPoint(WorldPointOfInterestKind kind, int regionIndex, int x, int y)
        {
            long key = ((long)kind << 32) | (uint)regionIndex;
            if (PointKeys.Add(key))
                PointsOfInterest.Add(new WorldPointOfInterest(kind, x, y));
        }

        private static void AddCraftingStationPoint(int tileType, int regionIndex, int x, int y)
        {
            long key = ((long)WorldPointOfInterestKind.CraftingStation << 56) |
                ((long)(ushort)tileType << 32) | (uint)regionIndex;
            if (PointKeys.Add(key))
                PointsOfInterest.Add(new WorldPointOfInterest(WorldPointOfInterestKind.CraftingStation, x, y, tileType));
        }

        private static bool IsCraftingStationTile(int tileType)
        {
            switch (tileType)
            {
                case TileID.WorkBenches:
                case TileID.Furnaces:
                case TileID.Anvils:
                case TileID.Hellforge:
                case TileID.AdamantiteForge:
                case TileID.MythrilAnvil:
                case TileID.TinkerersWorkbench:
                case TileID.ImbuingStation:
                case TileID.AlchemyTable:
                case TileID.Bottles:
                case TileID.CookingPots:
                case TileID.Sawmill:
                case TileID.Loom:
                case TileID.Kegs:
                case TileID.CrystalBall:
                case TileID.Autohammer:
                case TileID.LunarCraftingStation:
                case TileID.Bookcases:
                case TileID.DemonAltar:
                    return true;
                default:
                    return false;
            }
        }

        private static void AddExactPoint(WorldPointOfInterestKind kind, int x, int y)
        {
            long key = ((long)kind << 48) | ((long)(ushort)x << 24) | (uint)(ushort)y;
            if (PointKeys.Add(key))
                PointsOfInterest.Add(new WorldPointOfInterest(kind, x, y));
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

        private static void CompleteScan()
        {
            if (!_chestsIndexed)
                RefreshChests();

            _scanComplete = true;
            TerrariaKnowledgeCatalog.RefreshWorldProgress();
        }

        public static void MarkTileDirty(int tileX, int tileY)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || !_scanComplete ||
                tileX < 0 || tileY < 0 || tileX >= _worldWidth || tileY >= _worldHeight)
                return;

            int regionX = tileX / RegionSize;
            int regionY = tileY / RegionSize;
            DirtyRegions.Add(regionX + regionY * _regionsWide);
            _chestsNeedRefresh = true;
        }

        private static void ProcessDirtyRegion()
        {
            if (DirtyRegions.Count == 0)
                return;

            int regionIndex = -1;
            foreach (int candidate in DirtyRegions)
            {
                regionIndex = candidate;
                break;
            }

            if (regionIndex < 0)
                return;

            DirtyRegions.Remove(regionIndex);
            int regionX = regionIndex % _regionsWide;
            int regionY = regionIndex / _regionsWide;
            int left = regionX * RegionSize;
            int top = regionY * RegionSize;
            int right = Math.Min(_worldWidth, left + RegionSize);
            int bottom = Math.Min(_worldHeight, top + RegionSize);

            OreLocations.RemoveAll(node => node.X >= left && node.X < right && node.Y >= top && node.Y < bottom);
            PointsOfInterest.RemoveAll(point =>
                point.Kind != WorldPointOfInterestKind.Chest &&
                point.X >= left && point.X < right && point.Y >= top && point.Y < bottom);

            PointKeys.Clear();
            foreach (WorldPointOfInterest point in PointsOfInterest)
                AddPointKey(point);

            _regionFlags[regionIndex] = 0;
            _regionOreCounts[regionIndex] = 0;

            for (int y = top; y < bottom; y++)
            {
                for (int x = left; x < right; x++)
                    IndexTile(x, y);
            }
        }

        private static void RefreshChests()
        {
            PointsOfInterest.RemoveAll(point => point.Kind == WorldPointOfInterestKind.Chest);
            ChestLootIndex.Clear();
            IndexChests();
            _chestsIndexed = true;
            _chestsNeedRefresh = false;
            _lastChestRefreshTick = Main.GameUpdateCount;
        }

        private static void IndexChests()
        {
            if (Main.chest == null)
                return;

            for (int i = 0; i < Main.chest.Length; i++)
            {
                Chest chest = Main.chest[i];
                if (chest == null || chest.x <= 0 || chest.y <= 0 || chest.item == null)
                    continue;

                PointsOfInterest.Add(new WorldPointOfInterest(WorldPointOfInterestKind.Chest, chest.x, chest.y, i));
                for (int itemIndex = 0; itemIndex < chest.item.Length; itemIndex++)
                {
                    Item item = chest.item[itemIndex];
                    if (item == null || item.type <= ItemID.None || item.stack <= 0)
                        continue;

                    ChestLootIndex.Add(chest.x);
                    ChestLootIndex.Add(chest.y);
                    ChestLootIndex.Add(item.type);
                    ChestLootIndex.Add(item.stack);
                }
            }
        }

        public static WorldBiomeFlags GetRegionFlags(int tileX, int tileY)
        {
            if (tileX < 0 || tileY < 0 || tileX >= _worldWidth || tileY >= _worldHeight || _regionsWide <= 0)
                return WorldBiomeFlags.None;

            int index = (tileX / RegionSize) + (tileY / RegionSize) * _regionsWide;
            if (index < 0 || index >= _regionFlags.Length)
                return WorldBiomeFlags.None;

            return (WorldBiomeFlags)_regionFlags[index];
        }

        public static int GetRegionOreCount(int tileX, int tileY)
        {
            if (tileX < 0 || tileY < 0 || tileX >= _worldWidth || tileY >= _worldHeight || _regionsWide <= 0)
                return 0;

            int index = (tileX / RegionSize) + (tileY / RegionSize) * _regionsWide;
            return index >= 0 && index < _regionOreCounts.Length ? _regionOreCounts[index] : 0;
        }

        public static bool HasOreInWorld(int itemType)
        {
            if (itemType <= ItemID.None)
                return false;
            foreach (WorldResourceLocation location in OreLocations)
            {
                if (location.ItemType == itemType)
                    return true;
            }
            return false;
        }

        public static bool HasBiome(WorldBiomeFlags biome)
        {
            foreach (int flags in _regionFlags)
            {
                if (((WorldBiomeFlags)flags & biome) != 0)
                    return true;
            }
            return false;
        }

        public static bool TryFindNearestOre(int itemType, int fromTileX, int fromTileY, out WorldResourceLocation result)
        {
            result = default;
            if (!_scanComplete || OreLocations.Count == 0)
                return false;

            long bestDistance = long.MaxValue;
            bool found = false;
            foreach (WorldResourceLocation node in OreLocations)
            {
                if (itemType > ItemID.None && node.ItemType != itemType)
                    continue;

                long dx = node.X - fromTileX;
                long dy = node.Y - fromTileY;
                long distance = dx * dx + dy * dy;
                if (distance >= bestDistance)
                    continue;

                bestDistance = distance;
                result = node;
                found = true;
            }

            return found;
        }

        public static bool TryFindNearestCraftingStation(int stationTileType, int fromTileX, int fromTileY, out WorldPointOfInterest result)
        {
            result = default;
            if (!_scanComplete)
                return false;

            long bestDistance = long.MaxValue;
            bool found = false;
            foreach (WorldPointOfInterest point in PointsOfInterest)
            {
                if (point.Kind != WorldPointOfInterestKind.CraftingStation || point.Data != stationTileType)
                    continue;

                Tile tile = Framing.GetTileSafely(point.X, point.Y);
                if (!tile.HasTile || tile.TileType != stationTileType)
                    continue;

                long dx = point.X - fromTileX;
                long dy = point.Y - fromTileY;
                long distance = dx * dx + dy * dy;
                if (distance >= bestDistance)
                    continue;

                bestDistance = distance;
                result = point;
                found = true;
            }
            return found;
        }

        public static bool TryFindNearestPoint(WorldPointOfInterestKind kind, int fromTileX, int fromTileY, out WorldPointOfInterest result)
        {
            result = default;
            if (!_scanComplete)
                return false;

            long bestDistance = long.MaxValue;
            bool found = false;
            foreach (WorldPointOfInterest point in PointsOfInterest)
            {
                if (point.Kind != kind)
                    continue;
                Tile live = Framing.GetTileSafely(point.X, point.Y);
                if ((kind == WorldPointOfInterestKind.PlanteraBulb && (!live.HasTile || live.IsActuated || live.TileType != TileID.PlanteraBulb)) ||
                    (kind == WorldPointOfInterestKind.TempleAltar && (!live.HasTile || live.IsActuated || live.TileType != TileID.LihzahrdAltar)) ||
                    (kind == WorldPointOfInterestKind.LockedTempleDoor && (!live.HasTile || live.TileType != TileID.ClosedDoor || !WorldGen.IsLockedDoor(point.X, point.Y))) ||
                    (kind == WorldPointOfInterestKind.UnderworldLava && (live.LiquidType != LiquidID.Lava || live.LiquidAmount < 100 || WorldGen.SolidTile(point.X,point.Y))))
                    continue;

                long dx = point.X - fromTileX;
                long dy = point.Y - fromTileY;
                long distance = dx * dx + dy * dy;
                if (distance >= bestDistance)
                    continue;

                bestDistance = distance;
                result = point;
                found = true;
            }

            return found;
        }

        public static void MarkChestLootDirty()
        {
            if (Main.netMode != NetmodeID.MultiplayerClient)
                _chestsNeedRefresh = true;
        }

        public static bool TryFindNearestChestWithItem(int itemType, int fromTileX, int fromTileY, out int chestX, out int chestY)
        {
            chestX = -1;
            chestY = -1;
            if (!_scanComplete)
                return false;

            long bestDistance = long.MaxValue;
            for (int i = 0; i + 3 < ChestLootIndex.Count; i += 4)
            {
                if (ChestLootIndex[i + 2] != itemType)
                    continue;

                int x = ChestLootIndex[i];
                int y = ChestLootIndex[i + 1];
                long dx = x - fromTileX;
                long dy = y - fromTileY;
                long distance = dx * dx + dy * dy;
                if (distance >= bestDistance)
                    continue;

                bestDistance = distance;
                chestX = x;
                chestY = y;
            }

            return chestX >= 0;
        }

        public override void SaveWorldData(TagCompound tag)
        {
            tag["mapSchemaVersion"] = MapSchemaVersion;
            tag["mapWidth"] = _worldWidth;
            tag["mapHeight"] = _worldHeight;
            tag[ScanCursorTag] = _scanCursor;
            tag[ScanCompleteTag] = _scanComplete;
            tag["regionFlags"] = new List<int>(_regionFlags);
            tag["regionOreCounts"] = new List<int>(_regionOreCounts);

            var oreList = new List<int>(OreLocations.Count * 3);
            foreach (WorldResourceLocation node in OreLocations)
            {
                oreList.Add(node.X);
                oreList.Add(node.Y);
                oreList.Add(node.ItemType);
            }
            tag["mapOreLocations"] = oreList;

            var pointList = new List<int>(PointsOfInterest.Count * 4);
            foreach (WorldPointOfInterest point in PointsOfInterest)
            {
                pointList.Add((int)point.Kind);
                pointList.Add(point.X);
                pointList.Add(point.Y);
                pointList.Add(point.Data);
            }
            tag["mapPointsOfInterest"] = pointList;
            tag["mapChestLoot"] = new List<int>(ChestLootIndex);
            tag["mapChestsIndexed"] = _chestsIndexed;
            tag["mapChestsNeedRefresh"] = _chestsNeedRefresh;
            tag["mapDirtyRegions"] = new List<int>(DirtyRegions);
        }

        public override void LoadWorldData(TagCompound tag)
        {
            ResetAll();
            if (!tag.ContainsKey("mapSchemaVersion") || tag.GetInt("mapSchemaVersion") < MapSchemaVersion)
            {
                EnsureMapDimensions();
                ResetScan();
                return;
            }

            if (!tag.ContainsKey("mapWidth") || !tag.ContainsKey("mapHeight"))
            {
                EnsureMapDimensions();
                return;
            }

            _worldWidth = tag.GetInt("mapWidth");
            _worldHeight = tag.GetInt("mapHeight");
            if (_worldWidth != Main.maxTilesX || _worldHeight != Main.maxTilesY)
            {
                ResetAll();
                EnsureMapDimensions();
                return;
            }

            _regionsWide = (_worldWidth + RegionSize - 1) / RegionSize;
            _regionsHigh = (_worldHeight + RegionSize - 1) / RegionSize;
            int regionCount = _regionsWide * _regionsHigh;
            _regionFlags = LoadIntArray(tag, "regionFlags", regionCount);
            _regionOreCounts = LoadIntArray(tag, "regionOreCounts", regionCount);
            _scanCursor = Math.Max(0, Math.Min(_worldWidth * _worldHeight, tag.ContainsKey(ScanCursorTag) ? tag.GetInt(ScanCursorTag) : 0));
            _scanComplete = tag.ContainsKey(ScanCompleteTag) && tag.GetBool(ScanCompleteTag);
            _chestsIndexed = tag.ContainsKey("mapChestsIndexed") && tag.GetBool("mapChestsIndexed");
            _chestsNeedRefresh = tag.ContainsKey("mapChestsNeedRefresh") && tag.GetBool("mapChestsNeedRefresh");
            if (tag.ContainsKey("mapDirtyRegions"))
            {
                IList<int> dirtyRegions = tag.GetList<int>("mapDirtyRegions");
                foreach (int region in dirtyRegions)
                {
                    if (region >= 0 && region < regionCount)
                        DirtyRegions.Add(region);
                }
            }

            if (tag.ContainsKey("mapOreLocations"))
            {
                IList<int> values = tag.GetList<int>("mapOreLocations");
                for (int i = 0; i + 2 < values.Count; i += 3)
                {
                    if (values[i] >= 0 && values[i] < _worldWidth &&
                        values[i + 1] >= 0 && values[i + 1] < _worldHeight &&
                        values[i + 2] > ItemID.None)
                        OreLocations.Add(new WorldResourceLocation(values[i], values[i + 1], values[i + 2]));
                }
            }

            if (tag.ContainsKey("mapPointsOfInterest"))
            {
                IList<int> values = tag.GetList<int>("mapPointsOfInterest");
                for (int i = 0; i + 3 < values.Count; i += 4)
                {
                    int kind = values[i];
                    int x = values[i + 1];
                    int y = values[i + 2];
                    int data = values[i + 3];
                    if (kind >= (int)WorldPointOfInterestKind.Chest && kind <= (int)WorldPointOfInterestKind.UnderworldLava &&
                        x >= 0 && x < _worldWidth && y >= 0 && y < _worldHeight)
                    {
                        var point = new WorldPointOfInterest((WorldPointOfInterestKind)kind, x, y, data);
                        PointsOfInterest.Add(point);
                        AddPointKey(point);
                    }
                }
            }

            if (tag.ContainsKey("mapChestLoot"))
            {
                IList<int> values = tag.GetList<int>("mapChestLoot");
                for (int i = 0; i + 3 < values.Count; i += 4)
                {
                    ChestLootIndex.Add(values[i]);
                    ChestLootIndex.Add(values[i + 1]);
                    ChestLootIndex.Add(values[i + 2]);
                    ChestLootIndex.Add(values[i + 3]);
                }
            }
        }

        private static void AddPointKey(WorldPointOfInterest point)
        {
            if (point.Kind == WorldPointOfInterestKind.Dungeon ||
                point.Kind == WorldPointOfInterestKind.JungleTemple ||
                point.Kind == WorldPointOfInterestKind.SkyIsland ||
                point.Kind == WorldPointOfInterestKind.UnderworldLava)
            {
                int regionX = point.X / RegionSize;
                int regionY = point.Y / RegionSize;
                int regionIndex = regionX + regionY * _regionsWide;
                PointKeys.Add(((long)point.Kind << 32) | (uint)regionIndex);
            }
            else if (point.Kind == WorldPointOfInterestKind.CraftingStation)
            {
                int regionX = point.X / RegionSize;
                int regionY = point.Y / RegionSize;
                int regionIndex = regionX + regionY * _regionsWide;
                PointKeys.Add(((long)WorldPointOfInterestKind.CraftingStation << 56) |
                    ((long)(ushort)point.Data << 32) | (uint)regionIndex);
            }
            else
            {
                PointKeys.Add(((long)point.Kind << 48) | ((long)(ushort)point.X << 24) | (uint)(ushort)point.Y);
            }
        }

        private static int[] LoadIntArray(TagCompound tag, string key, int expectedCount)
        {
            var result = new int[expectedCount];
            if (!tag.ContainsKey(key))
                return result;

            IList<int> values = tag.GetList<int>(key);
            int count = Math.Min(values.Count, expectedCount);
            for (int i = 0; i < count; i++)
                result[i] = Math.Max(0, values[i]);
            return result;
        }
    }
}