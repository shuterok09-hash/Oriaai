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
            if (centerTileX < 2 || centerTileX >= Main.maxTilesX - 2 ||
                feetTileY < 3 || feetTileY >= Main.maxTilesY - 1)
                return LavaHazardPenalty;

            bool lavaImmune = traversalPlayer != null && traversalPlayer.lavaImmune;
            int penalty = 0;
            for (int x = centerTileX - 1; x <= centerTileX + 1; x++)
            {
                for (int y = feetTileY - 3; y <= feetTileY + 1; y++)
                {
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
                            penalty = Math.Max(penalty, 45);
                    }

                    if (!tile.HasTile)
                        continue;

                    ushort type = tile.TileType;
                    if (type == TileID.Spikes || type == TileID.WoodenSpikes)
                        penalty = Math.Max(penalty, SpikeHazardPenalty);
                    else if (type == TileID.Traps || type == TileID.GeyserTrap ||
                        type == TileID.Explosives || type == TileID.Boulder ||
                        type == TileID.BouncyBoulder)
                        penalty = Math.Max(penalty, TrapHazardPenalty);
                    else if (type == TileID.Cactus)
                        penalty = Math.Max(penalty, 700);
                }
            }

            return penalty;
        }

        public static bool IsSafeLandingAt(int centerTileX, int feetTileY, Player traversalPlayer)
        {
            return GetTraversalRiskPenalty(centerTileX, feetTileY, traversalPlayer) < CriticalHazardPenalty;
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
            if (!TryFindNearestOpenCell(fromTileX, fromFeetTileY, 4, columns, rows, openCache, traversalPlayer, allowCriticalRisk: true, out int startId) ||
                !TryFindNearestOpenCell(targetTileX, targetTileY, 9, columns, rows, openCache, traversalPlayer, allowCriticalRisk: false, out int goalId))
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
                    if (tile.HasTile && Main.tileSolid[tile.TileType])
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