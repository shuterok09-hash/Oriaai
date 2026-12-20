using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace OriaAI.Content.Systems
{
    /// <summary>
    /// Coarse global route planner over walk-through space. Nodes are sampled
    /// every four tiles; Terraria gravity, collisions and the local controller
    /// remain responsible for executing the route.
    /// </summary>
    public static class WorldNavigationSystem
    {
        public const int CellSize = 4;
        public const int CriticalHazardPenalty = 600;
        private const int MaximumExpandedNodes = 18000;
        private const int LavaHazardPenalty = 1800;
        private const int TrapHazardPenalty = 1100;
        private const int SpikeHazardPenalty = 1250;
        public const int DynamicHazardPenalty = 1500;
        public const int HostileNpcThreatPenalty = 900;
        public const int DefensiveRetreatHealthPercent = 35;
        public const int DefensiveRetreatDurationTicks = 90;
        public const int RecentDamagePenalty = 950;
        public const int NavigationFailurePenalty = 720;
        public const int RecentWireHazardDuration = 180;
        public const int RecentDamageDuration = 240;
        public const int RecentNavigationFailureDuration = 180;

        private static readonly Dictionary<long, long> RecentWireActivations = new Dictionary<long, long>();
        private static readonly Dictionary<long, long> RecentDamageLocations = new Dictionary<long, long>();
        private static readonly Dictionary<long, long> RecentNavigationFailures = new Dictionary<long, long>();
        private static readonly HashSet<long> ProjectileThreatTiles = new HashSet<long>();
        private static readonly HashSet<long> HostileNpcThreatTiles = new HashSet<long>();
        private static long ProjectileThreatSnapshotTick = -1;
        private const int ProjectilePredictionHorizonTicks = 24;
        private const int ProjectilePredictionStepTicks = 3;
        private const int HostileNpcPredictionHorizonTicks = 24;
        private const int HostileNpcPredictionStepTicks = 6;

        private struct OpenNode
        {
            public int Id;
            public int Cost;
            public int Priority;
            public OpenNode(int id, int cost, int priority)
            {
                Id = id;
                Cost = cost;
                Priority = priority;
            }
        }

        public static int LastExpandedNodeCount { get; private set; }

        /// <summary>
        /// Estimates traversal risk around a coarse navigation cell. High-risk
        /// cells remain traversable when no alternative exists, but A* prefers
        /// clear ground and the local controller can turn away from immediate hazards.
        /// </summary>
        public static int GetTraversalRiskPenalty(int centerTileX, int feetTileY, Player traversalPlayer)
        {
            return GetTraversalRiskPenalty(centerTileX, feetTileY, traversalPlayer, (long)Main.GameUpdateCount);
        }

        /// <summary>
        /// Deterministic overload used by the server runtime tests. The live game
        /// path always supplies Main.GameUpdateCount through the three-argument overload.
        /// </summary>
        public static int GetTraversalRiskPenalty(
            int centerTileX, int feetTileY, Player traversalPlayer, long currentTick)
        {
            if (centerTileX < 2 || centerTileX >= Main.maxTilesX - 2 ||
                feetTileY < 3 || feetTileY >= Main.maxTilesY - 1)
                return LavaHazardPenalty;

            RefreshProjectileThreatSnapshot(currentTick);
            bool lavaImmune = traversalPlayer != null && traversalPlayer.lavaImmune;
            bool canWalkOnLiquids = traversalPlayer != null &&
                (traversalPlayer.waterWalk || traversalPlayer.waterWalk2);
            int penalty = 0;
            for (int x = centerTileX - 1; x <= centerTileX + 1; x++)
            {
                for (int y = feetTileY - 3; y <= feetTileY + 1; y++)
                {
                    long tileKey = GetTileKey(x, y);
                    if (ProjectileThreatTiles.Contains(tileKey))
                        penalty = Math.Max(penalty, DynamicHazardPenalty);
                    if (HostileNpcThreatTiles.Contains(tileKey))
                        penalty = Math.Max(penalty, HostileNpcThreatPenalty);
                    if (HasRecentMemory(RecentWireActivations, tileKey, currentTick, RecentWireHazardDuration))
                        penalty = Math.Max(penalty, DynamicHazardPenalty);
                    if (HasRecentMemory(RecentDamageLocations, tileKey, currentTick, RecentDamageDuration))
                        penalty = Math.Max(penalty, RecentDamagePenalty);
                    if (HasRecentMemory(RecentNavigationFailures, tileKey, currentTick, RecentNavigationFailureDuration))
                        penalty = Math.Max(penalty, NavigationFailurePenalty);

                    Tile tile = Framing.GetTileSafely(x, y);
                    if (tile.LiquidAmount > 0)
                    {
                        if (tile.LiquidType == LiquidID.Lava && !lavaImmune)
                            penalty = Math.Max(penalty, LavaHazardPenalty);
                        else if (tile.LiquidType == LiquidID.Shimmer)
                            penalty = Math.Max(penalty, 700);
                        else if (tile.LiquidType == LiquidID.Honey && tile.LiquidAmount >= 160)
                            penalty = Math.Max(penalty, 180);
                        else if (tile.LiquidType == LiquidID.Water && tile.LiquidAmount >= 224)
                            penalty = Math.Max(penalty, canWalkOnLiquids ? 20 : 45);
                    }

                    if (!tile.HasUnactuatedTile)
                        continue;

                    ushort type = tile.TileType;
                    if (type == TileID.Spikes || type == TileID.WoodenSpikes)
                        penalty = Math.Max(penalty, SpikeHazardPenalty);
                    else if (IsMechanicalHazardTile(type))
                    {
                        int trapPenalty = HasWire(tile) ? DynamicHazardPenalty : TrapHazardPenalty;
                        penalty = Math.Max(penalty, trapPenalty);
                    }
                    else if (type == TileID.Cactus)
                        penalty = Math.Max(penalty, 700);
                }
            }

            return penalty;
        }

        public static bool IsSafeLandingAt(int centerTileX, int feetTileY, Player traversalPlayer)
        {
            return IsSafeLandingAt(centerTileX, feetTileY, traversalPlayer, (long)Main.GameUpdateCount);
        }

        public static bool IsSafeLandingAt(
            int centerTileX, int feetTileY, Player traversalPlayer, long currentTick)
        {
            return GetTraversalRiskPenalty(centerTileX, feetTileY, traversalPlayer, currentTick) <
                CriticalHazardPenalty;
        }

        public static bool IsMechanicalHazardTile(int type)
        {
            return type == TileID.Traps || type == TileID.GeyserTrap ||
                type == TileID.Explosives || type == TileID.Boulder ||
                type == TileID.BouncyBoulder;
        }

        private static bool HasWire(Tile tile)
        {
            return tile.RedWire || tile.BlueWire || tile.GreenWire || tile.YellowWire;
        }

        private static long GetTileKey(int x, int y)
        {
            return ((long)y << 32) | (uint)x;
        }

        private static bool HasRecentMemory(
            Dictionary<long, long> memory, long key, long currentTick, int lifetime)
        {
            if (!memory.TryGetValue(key, out long recordedTick))
                return false;

            long age = currentTick - recordedTick;
            if (age >= 0 && age <= lifetime)
                return true;

            memory.Remove(key);
            return false;
        }

        public static void RecordWireHazardActivation(int x, int y, int type)
        {
            RecordWireHazardActivation(x, y, type, (long)Main.GameUpdateCount);
        }

        public static void RecordWireHazardActivation(int x, int y, int type, long currentTick)
        {
            if (x < 0 || y < 0 || x >= Main.maxTilesX || y >= Main.maxTilesY ||
                !IsMechanicalHazardTile(type))
                return;

            RecentWireActivations[GetTileKey(x, y)] = currentTick;
            PruneHazardMemory(currentTick);
        }

        public static void RecordDamageHazard(int centerTileX, int feetTileY)
        {
            RecordDamageHazard(centerTileX, feetTileY, (long)Main.GameUpdateCount);
        }

        public static void RecordDamageHazard(int centerTileX, int feetTileY, long currentTick)
        {
            // Remember the observed impact tile, not a wide 3x3 block. The
            // surrounding body probe already expands this into a cautious cell,
            // while adjacent cells stay available as escape directions.
            if (centerTileX >= 0 && feetTileY >= 0 &&
                centerTileX < Main.maxTilesX && feetTileY < Main.maxTilesY)
                RecentDamageLocations[GetTileKey(centerTileX, feetTileY)] = currentTick;

            PruneHazardMemory(currentTick);
        }

        public static void RecordNavigationFailure(int centerTileX, int feetTileY)
        {
            RecordNavigationFailure(centerTileX, feetTileY, (long)Main.GameUpdateCount);
        }

        public static void RecordNavigationFailure(int centerTileX, int feetTileY, long currentTick)
        {
            for (int x = centerTileX - 1; x <= centerTileX + 1; x++)
                for (int y = feetTileY - 1; y <= feetTileY + 1; y++)
                    if (x >= 0 && y >= 0 && x < Main.maxTilesX && y < Main.maxTilesY)
                        RecentNavigationFailures[GetTileKey(x, y)] = currentTick;

            PruneHazardMemory(currentTick);
        }

        public static bool IsHostileNpcThreat(NPC npc)
        {
            return npc != null && npc.active && !npc.friendly && !npc.townNPC &&
                npc.life > 0 && npc.damage > 0 && npc.width > 0 && npc.height > 0;
        }

        public static int GetHostileNpcThreatPenalty(
            int centerTileX, int feetTileY, Player traversalPlayer)
        {
            return GetHostileNpcThreatPenalty(
                centerTileX, feetTileY, traversalPlayer, (long)Main.GameUpdateCount);
        }

        public static int GetHostileNpcThreatPenalty(
            int centerTileX, int feetTileY, Player traversalPlayer, long currentTick)
        {
            if (centerTileX < 2 || centerTileX >= Main.maxTilesX - 2 ||
                feetTileY < 3 || feetTileY >= Main.maxTilesY - 1)
                return LavaHazardPenalty;

            RefreshProjectileThreatSnapshot(currentTick);
            for (int x = centerTileX - 1; x <= centerTileX + 1; x++)
            {
                for (int y = feetTileY - 3; y <= feetTileY + 1; y++)
                {
                    if (HostileNpcThreatTiles.Contains(GetTileKey(x, y)))
                        return HostileNpcThreatPenalty;
                }
            }

            return 0;
        }

        public static int SelectHostileNpcEvadeDirection(
            int currentDirection, int currentThreat, int forwardThreat,
            int reverseThreat, int leftThreat, int rightThreat)
        {
            int direction = currentDirection == 0 ? 1 : Math.Sign(currentDirection);
            if (forwardThreat >= HostileNpcThreatPenalty &&
                reverseThreat + 150 < forwardThreat)
                return -direction;

            if (currentThreat >= HostileNpcThreatPenalty)
            {
                if (leftThreat + 150 < rightThreat && leftThreat < currentThreat)
                    return -1;
                if (rightThreat + 150 < leftThreat && rightThreat < currentThreat)
                    return 1;
            }

            // Equal-risk lanes deliberately preserve the current heading.
            return direction;
        }

        /// <summary>
        /// Low health plus a hostile NPC in the current, forward or reverse lane
        /// temporarily takes priority over exploration and resource collection.
        /// </summary>
        public static bool ShouldEnterDefensiveRetreat(
            int life, int maxLife, int currentThreat, int forwardThreat, int reverseThreat)
        {
            if (life <= 0 || maxLife <= 0 ||
                (long)life * 100L > (long)maxLife * DefensiveRetreatHealthPercent)
                return false;

            return currentThreat >= HostileNpcThreatPenalty ||
                forwardThreat >= HostileNpcThreatPenalty ||
                reverseThreat >= HostileNpcThreatPenalty;
        }

        /// <summary>
        /// Prefer the current heading when it is clear; reverse only when the
        /// forward lane is threatened. Return zero when neither lane is safe.
        /// </summary>
        public static int SelectDefensiveRetreatDirection(
            int currentDirection, int forwardThreat, int reverseThreat)
        {
            int direction = currentDirection == 0 ? 1 : Math.Sign(currentDirection);
            if (forwardThreat < HostileNpcThreatPenalty)
                return direction;
            if (reverseThreat < HostileNpcThreatPenalty)
                return -direction;

            return 0;
        }

        public static bool ShouldSuppressJumpTowardHostileNpc(
            int currentThreat, int forwardThreat)
        {
            return currentThreat >= HostileNpcThreatPenalty ||
                forwardThreat >= HostileNpcThreatPenalty;
        }

        public static void ClearHazardMemory()
        {
            RecentWireActivations.Clear();
            RecentDamageLocations.Clear();
            RecentNavigationFailures.Clear();
            ProjectileThreatTiles.Clear();
            HostileNpcThreatTiles.Clear();
            ProjectileThreatSnapshotTick = -1;
        }

        /// <summary>
        /// Builds one short-horizon threat field per world tick. The local
        /// controller and A* share it, avoiding a full projectile-array scan per node.
        /// Straight-line extrapolation is intentionally conservative and short-lived;
        /// Terraria remains authoritative for actual projectile motion and collision.
        /// </summary>
        private static void RefreshProjectileThreatSnapshot(long currentTick)
        {
            if (ProjectileThreatSnapshotTick == currentTick)
                return;

            ProjectileThreatTiles.Clear();
            HostileNpcThreatTiles.Clear();
            ProjectileThreatSnapshotTick = currentTick;
            if (Main.maxTilesX <= 0 || Main.maxTilesY <= 0)
                return;

            if (Main.projectile != null)
            {
                for (int i = 0; i < Main.projectile.Length; i++)
                {
                    Projectile projectile = Main.projectile[i];
                    if (projectile == null || !projectile.active || !projectile.hostile ||
                        projectile.friendly || projectile.damage <= 0 ||
                        projectile.width <= 0 || projectile.height <= 0)
                        continue;

                    for (int tick = 0; tick <= ProjectilePredictionHorizonTicks;
                        tick += ProjectilePredictionStepTicks)
                    {
                        float futureLeft = projectile.position.X + projectile.velocity.X * tick;
                        float futureTop = projectile.position.Y + projectile.velocity.Y * tick;
                        int minTileX = Math.Max(0, (int)Math.Floor(futureLeft / 16f));
                        int minTileY = Math.Max(0, (int)Math.Floor(futureTop / 16f));
                        int maxTileX = Math.Min(Main.maxTilesX - 1,
                            (int)Math.Floor((futureLeft + projectile.width - 1f) / 16f));
                        int maxTileY = Math.Min(Main.maxTilesY - 1,
                            (int)Math.Floor((futureTop + projectile.height - 1f) / 16f));

                        for (int tileX = minTileX; tileX <= maxTileX; tileX++)
                            for (int tileY = minTileY; tileY <= maxTileY; tileY++)
                                ProjectileThreatTiles.Add(GetTileKey(tileX, tileY));
                    }
                }
            }

            // Ordinary and flying hostiles also contribute to the dynamic
            // navigation field. No-gravity NPCs receive a wider vertical envelope.
            if (Main.npc == null)
                return;

            for (int i = 0; i < Main.npc.Length; i++)
            {
                NPC npc = Main.npc[i];
                if (!IsHostileNpcThreat(npc))
                    continue;

                float horizontalMargin = 16f;
                float verticalMargin = npc.noGravity ? 32f : 16f;
                for (int tick = 0; tick <= HostileNpcPredictionHorizonTicks;
                    tick += HostileNpcPredictionStepTicks)
                {
                    float futureLeft = npc.position.X + npc.velocity.X * tick - horizontalMargin;
                    float futureTop = npc.position.Y + npc.velocity.Y * tick - verticalMargin;
                    float futureRight = npc.position.X + npc.width - 1f +
                        npc.velocity.X * tick + horizontalMargin;
                    float futureBottom = npc.position.Y + npc.height - 1f +
                        npc.velocity.Y * tick + verticalMargin;

                    int minTileX = Math.Max(0, (int)Math.Floor(futureLeft / 16f));
                    int minTileY = Math.Max(0, (int)Math.Floor(futureTop / 16f));
                    int maxTileX = Math.Min(Main.maxTilesX - 1,
                        (int)Math.Floor(futureRight / 16f));
                    int maxTileY = Math.Min(Main.maxTilesY - 1,
                        (int)Math.Floor(futureBottom / 16f));

                    for (int tileX = minTileX; tileX <= maxTileX; tileX++)
                        for (int tileY = minTileY; tileY <= maxTileY; tileY++)
                            HostileNpcThreatTiles.Add(GetTileKey(tileX, tileY));
                }
            }
        }

                private static void PruneHazardMemory(long currentTick)
        {
            PruneMemory(RecentWireActivations, currentTick, RecentWireHazardDuration);
            PruneMemory(RecentDamageLocations, currentTick, RecentDamageDuration);
            PruneMemory(RecentNavigationFailures, currentTick, RecentNavigationFailureDuration);
        }

        private static void PruneMemory(Dictionary<long, long> memory, long currentTick, int lifetime)
        {
            if (memory.Count <= 2048)
                return;

            var expired = new List<long>();
            foreach (KeyValuePair<long, long> entry in memory)
                if (currentTick - entry.Value > lifetime || currentTick < entry.Value)
                    expired.Add(entry.Key);

            foreach (long key in expired)
                memory.Remove(key);

            while (memory.Count > 2048)
            {
                long oldestKey = 0;
                long oldestTick = long.MaxValue;
                foreach (KeyValuePair<long, long> entry in memory)
                {
                    if (entry.Value >= oldestTick)
                        continue;
                    oldestTick = entry.Value;
                    oldestKey = entry.Key;
                }
                memory.Remove(oldestKey);
            }
        }

        public static bool TryFindRoute(int fromTileX, int fromFeetTileY, int targetTileX, int targetTileY, List<Point> route, Player traversalPlayer = null)
        {
            if (route == null)
                return false;
            route.Clear();
            LastExpandedNodeCount = 0;
            if (Main.maxTilesX < CellSize || Main.maxTilesY < CellSize ||
                targetTileX < 0 || targetTileY < 0 ||
                targetTileX >= Main.maxTilesX || targetTileY >= Main.maxTilesY)
                return false;

            int columns = (Main.maxTilesX + CellSize - 1) / CellSize;
            int rows = (Main.maxTilesY + CellSize - 1) / CellSize;
            var openCache = new Dictionary<int, bool>();
            var riskCache = new Dictionary<int, int>();
            if (!TryFindNearestOpenCell(fromTileX, fromFeetTileY, 4, columns, rows, openCache, traversalPlayer, true, out int startId) ||
                !TryFindNearestOpenCell(targetTileX, targetTileY, 9, columns, rows, openCache, traversalPlayer, false, out int goalId))
                return false;

            if (startId == goalId)
            {
                route.Add(CellToWorldPoint(startId, columns));
                return true;
            }

            var open = new List<OpenNode>();
            var cameFrom = new Dictionary<int, int>();
            var costs = new Dictionary<int, int>();
            var closed = new HashSet<int>();
            costs[startId] = 0;
            HeapPush(open, new OpenNode(startId, 0, Heuristic(startId, goalId, columns)));
            int[] dx = { 1, -1, 0, 0 };
            int[] dy = { 0, 0, 1, -1 };

            while (open.Count > 0 && LastExpandedNodeCount < MaximumExpandedNodes)
            {
                OpenNode current = HeapPop(open);
                if (!costs.TryGetValue(current.Id, out int knownCost) || current.Cost != knownCost)
                    continue;
                if (!closed.Add(current.Id))
                    continue;

                LastExpandedNodeCount++;
                if (current.Id == goalId)
                {
                    ReconstructRoute(cameFrom, startId, goalId, columns, route);
                    return route.Count > 0;
                }

                int currentX = current.Id % columns;
                int currentY = current.Id / columns;
                for (int direction = 0; direction < 4; direction++)
                {
                    int nextX = currentX + dx[direction];
                    int nextY = currentY + dy[direction];
                    if (nextX < 0 || nextY < 0 || nextX >= columns || nextY >= rows)
                        continue;

                    int nextId = nextX + nextY * columns;
                    if (closed.Contains(nextId) || !IsOpenCell(nextX, nextY, columns, rows, openCache))
                        continue;

                    if (!riskCache.TryGetValue(nextId, out int riskPenalty))
                    {
                        riskPenalty = GetTraversalRiskPenalty(
                            nextX * CellSize + CellSize / 2,
                            nextY * CellSize + CellSize / 2,
                            traversalPlayer);
                        riskCache[nextId] = riskPenalty;
                    }

                    int nextCost = current.Cost + 10 + riskPenalty;
                    if (costs.TryGetValue(nextId, out int oldCost) && nextCost >= oldCost)
                        continue;
                    costs[nextId] = nextCost;
                    cameFrom[nextId] = current.Id;
                    HeapPush(open, new OpenNode(nextId, nextCost, nextCost + Heuristic(nextId, goalId, columns)));
                }
            }
            return false;
        }

        private static bool TryFindNearestOpenCell(int tileX, int tileY, int maximumRadius, int columns, int rows,
            Dictionary<int, bool> cache, Player traversalPlayer, bool allowCriticalRisk, out int cellId)
        {
            cellId = -1;
            int centerX = Clamp(tileX / CellSize, 0, columns - 1);
            int centerY = Clamp(tileY / CellSize, 0, rows - 1);
            for (int radius = 0; radius <= maximumRadius; radius++)
            {
                int bestScore = int.MaxValue;
                int bestId = -1;
                for (int offsetY = -radius; offsetY <= radius; offsetY++)
                {
                    for (int offsetX = -radius; offsetX <= radius; offsetX++)
                    {
                        if (Math.Max(Math.Abs(offsetX), Math.Abs(offsetY)) != radius)
                            continue;
                        int x = centerX + offsetX;
                        int y = centerY + offsetY;
                        if (x < 0 || y < 0 || x >= columns || y >= rows)
                            continue;
                        int id = x + y * columns;
                        if (!IsOpenCell(x, y, columns, rows, cache))
                            continue;

                        int feetX = x * CellSize + CellSize / 2;
                        int feetY = y * CellSize + CellSize / 2;
                        int risk = GetTraversalRiskPenalty(feetX, feetY, traversalPlayer);
                        if (!allowCriticalRisk && risk >= CriticalHazardPenalty)
                            continue;

                        int score = (Math.Abs(offsetX) + Math.Abs(offsetY)) * 100 + risk;
                        if (score < bestScore)
                        {
                            bestScore = score;
                            bestId = id;
                        }
                    }
                }
                if (bestId >= 0)
                {
                    cellId = bestId;
                    return true;
                }
            }
            return false;
        }

        private static bool IsOpenCell(int cellX, int cellY, int columns, int rows, Dictionary<int, bool> cache)
        {
            if (cellX < 0 || cellY < 0 || cellX >= columns || cellY >= rows)
                return false;
            int id = cellX + cellY * columns;
            if (cache.TryGetValue(id, out bool cached))
                return cached;

            int feetX = cellX * CellSize + CellSize / 2;
            int feetY = cellY * CellSize + CellSize / 2;
            bool open = feetX >= 2 && feetX < Main.maxTilesX - 1 && feetY >= 3 && feetY < Main.maxTilesY;
            for (int x = feetX - 1; x <= feetX && open; x++)
            {
                for (int y = feetY - 3; y < feetY; y++)
                {
                    Tile tile = Framing.GetTileSafely(x, y);
                    if (tile.HasUnactuatedTile && Main.tileSolid[tile.TileType])
                    {
                        open = false;
                        break;
                    }
                }
            }
            cache[id] = open;
            return open;
        }

        private static void ReconstructRoute(Dictionary<int, int> cameFrom, int startId, int goalId, int columns, List<Point> route)
        {
            var reverse = new List<Point>();
            int current = goalId;
            reverse.Add(CellToWorldPoint(current, columns));
            while (current != startId && cameFrom.TryGetValue(current, out int previous))
            {
                current = previous;
                reverse.Add(CellToWorldPoint(current, columns));
            }
            if (current != startId)
                return;
            reverse.Reverse();
            route.AddRange(reverse);
        }

        private static Point CellToWorldPoint(int id, int columns)
        {
            int cellX = id % columns;
            int cellY = id / columns;
            return new Point(cellX * CellSize + CellSize / 2, cellY * CellSize + CellSize / 2);
        }

        private static int Heuristic(int from, int to, int columns)
        {
            int fromX = from % columns;
            int fromY = from / columns;
            int toX = to % columns;
            int toY = to / columns;
            return (Math.Abs(fromX - toX) + Math.Abs(fromY - toY)) * 10;
        }

        private static void HeapPush(List<OpenNode> heap, OpenNode value)
        {
            heap.Add(value);
            int index = heap.Count - 1;
            while (index > 0)
            {
                int parent = (index - 1) / 2;
                if (heap[parent].Priority <= heap[index].Priority)
                    break;
                OpenNode swap = heap[parent];
                heap[parent] = heap[index];
                heap[index] = swap;
                index = parent;
            }
        }

        private static OpenNode HeapPop(List<OpenNode> heap)
        {
            OpenNode result = heap[0];
            OpenNode last = heap[heap.Count - 1];
            heap.RemoveAt(heap.Count - 1);
            if (heap.Count == 0)
                return result;
            heap[0] = last;
            int index = 0;
            while (true)
            {
                int left = index * 2 + 1;
                int right = left + 1;
                if (left >= heap.Count)
                    break;
                int smallest = right < heap.Count && heap[right].Priority < heap[left].Priority ? right : left;
                if (heap[index].Priority <= heap[smallest].Priority)
                    break;
                OpenNode swap = heap[index];
                heap[index] = heap[smallest];
                heap[smallest] = swap;
                index = smallest;
            }
            return result;
        }

        private static int Clamp(int value, int minimum, int maximum)
        {
            return Math.Max(minimum, Math.Min(maximum, value));
        }
    }
}