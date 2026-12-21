using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using OriaAI.Content.Agents;
using OriaAI.Content.Systems;
using OriaAI.Content.Stages.Stage07_Campaign;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace OriaAI.Content.Agents
{
    /// <summary>Stage 4 navigation and survival policy, separated from Player-control orchestration.</summary>
    public sealed partial class AgentBrain
    {
        private void RegisterDamageHazard()
        {
            int centerX = Math.Max(2, Math.Min(Main.maxTilesX - 3, (int)(_player.Center.X / 16f)));
            int feetY = Math.Max(3, Math.Min(Main.maxTilesY - 2,
                (int)((_player.position.Y + _player.height) / 16f)));

            // Damage is a real-world observation from Terraria's Player update:
            // briefly distrust the exact area and immediately discard the old route.
            WorldNavigationSystem.RecordDamageHazard(centerX, feetY);
            _navigationRoute.Clear();
            _navigationIndex = 0;
            _navigationRefreshTimer = 0;
            _navigationTargetX = -1;
            _navigationTargetY = -1;
            _damageRecoveryTimer = 90;
            _stuckTimer = 0;
        }


        private Vector2 FindSafeRespawnPosition()
        {
            int spawnX = Math.Max(4, Math.Min(Main.maxTilesX - 5, Main.spawnTileX));
            int spawnY = Math.Max(5, Math.Min(Main.maxTilesY - 5, Main.spawnTileY));
            Vector2 safestOpenPosition = new Vector2(
                spawnX * 16f + 8f - _player.width * 0.5f,
                Math.Max(4, spawnY - 4) * 16f);
            int safestOpenRisk = int.MaxValue;

            // Search a substantially wider spawn neighborhood before falling
            // back to an open, lowest-risk position in a world with altered spawn terrain.
            for (int radius = 0; radius <= 40; radius++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    if (radius > 0 && Math.Abs(dx) != radius)
                        continue;
                    for (int dy = -8; dy <= 8; dy++)
                    {
                        int x = spawnX + dx;
                        int y = spawnY + dy;
                        if (x < 3 || x >= Main.maxTilesX - 3 || y < 4 || y >= Main.maxTilesY - 4)
                            continue;

                        Vector2 candidate = new Vector2(
                            x * 16f + 8f - _player.width * 0.5f,
                            y * 16f - _player.height);
                        if (Collision.SolidCollision(candidate, _player.width, _player.height))
                            continue;

                        int risk = WorldNavigationSystem.GetTraversalRiskPenalty(x, y, _player);
                        if (risk < safestOpenRisk)
                        {
                            safestOpenRisk = risk;
                            safestOpenPosition = candidate;
                        }
                        if (risk >= WorldNavigationSystem.CriticalHazardPenalty)
                            continue;

                        // Candidate feet align with the top of tile y;
                        // that same tile is the required landing support.
                        Tile support = Framing.GetTileSafely(x, y);
                        if (!support.HasUnactuatedTile ||
                            (!Main.tileSolid[support.TileType] && !Main.tileSolidTop[support.TileType]))
                            continue;

                        return candidate;
                    }
                }
            }

            return safestOpenPosition;
        }


        private static bool IsSolidSupportTile(int tileX, int tileY)
        {
            if (tileX < 1 || tileX >= Main.maxTilesX - 1 || tileY < 1 || tileY >= Main.maxTilesY - 1)
                return false;

            Tile tile = Framing.GetTileSafely(tileX, tileY);
            return tile.HasUnactuatedTile &&
                (Main.tileSolid[tile.TileType] || Main.tileSolidTop[tile.TileType]);
        }


        private bool HasSafeDropAhead(int direction)
        {
            int centerTileX = (int)(_player.Center.X / 16f) + direction;
            int feetTileY = (int)((_player.position.Y + _player.height + 1f) / 16f);
            return HasSafeDropAt(centerTileX, feetTileY, 1);
        }


        private bool HasSafeDropAt(int centerTileX, int feetTileY, int minimumDrop = 1)
        {
            if (centerTileX < 3 || centerTileX >= Main.maxTilesX - 3)
                return false;

            int currentCenterX = (int)(_player.Center.X / 16f);
            int approachDirection = Math.Sign(centerTileX - currentCenterX);
            bool immediateStep = approachDirection != 0 &&
                Math.Abs(centerTileX - currentCenterX) <= 1;
            int bodyHeightTiles = Math.Max(1, (_player.height + 15) / 16);

            // A normal one-way descent is often only one to three tiles.
            // Treating those as unsafe makes the local controller reverse at
            // every small ledge and can produce endless left/right oscillation.
            for (int drop = Math.Max(1, minimumDrop); drop <= MaxSafeDropDepth; drop++)
            {
                int landingY = feetTileY + drop;
                if (landingY >= Main.maxTilesY - 2 || !IsSolidSupportTile(centerTileX, landingY))
                    continue;

                bool shaftIsClear = true;

                // Check both the falling shaft and the final Player body box.
                // For an immediate step, the block supporting the Player at the
                // trailing edge is expected to touch the body row; it must not be
                // mistaken for a wall inside the descent corridor.
                int firstClearY = Math.Min(feetTileY + 1, landingY - bodyHeightTiles);
                for (int y = firstClearY; y < landingY && shaftIsClear; y++)
                {
                    for (int x = centerTileX - 1; x <= centerTileX + 1; x++)
                    {
                        if (immediateStep && y == feetTileY &&
                            x == centerTileX - approachDirection)
                            continue;

                        Tile tile = Framing.GetTileSafely(x, y);
                        if (tile.HasUnactuatedTile && Main.tileSolid[tile.TileType])
                        {
                            shaftIsClear = false;
                            break;
                        }
                    }
                }

                if (shaftIsClear &&
                    WorldNavigationSystem.IsSafeLandingAt(centerTileX, landingY, _player))
                    return true;
            }

            return false;
        }


        private int FindNearbyCaveOpeningDirection()
        {
            if (IsUnderground)
                return 0;

            int originX = (int)(_player.Center.X / 16f);
            int feetY = (int)((_player.position.Y + _player.height + 1f) / 16f);

            for (int distance = 5; distance <= CaveSearchRangeX; distance += 2)
            {
                if (HasSafeDropAt(originX + distance, feetY, 4))
                    return 1;

                if (HasSafeDropAt(originX - distance, feetY, 4))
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

            int centerX = (int)(_player.Center.X / 16f);
            int centerY = (int)(_player.Center.Y / 16f);
            int minX = Math.Max(5, centerX - CaveSearchRangeX);
            int maxX = Math.Min(Main.maxTilesX - 5, centerX + CaveSearchRangeX);
            int minY = Math.Max(5, centerY - CaveSearchRangeY);
            int maxY = Math.Min(Main.maxTilesY - 5, centerY + CaveSearchRangeY);
            int bestScore = int.MaxValue;
            int bestDirection = 0;
            _oreTargetItemType = ItemID.None;

            for (int x = minX; x <= maxX; x++)
            {
                if (x == centerX)
                    continue;

                for (int y = minY; y <= maxY; y++)
                {
                    Tile tile = Framing.GetTileSafely(x, y);
                    if (!tile.HasTile || GetOreItemForTile(tile.TileType) == 0 ||
                        _character.BestPickaxePower < GetRequiredPickaxePower(tile.TileType))
                        continue;

                    int score = Math.Abs(x - centerX) + Math.Abs(y - centerY) * 2;
                    if (score >= bestScore)
                        continue;

                    bestScore = score;
                    bestDirection = x > centerX ? 1 : -1;
                    _oreTargetItemType = GetOreItemForTile(tile.TileType);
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


        private void UpdateSurvival()
        {
            _character.UpdateSurvivalTimers();
            if (_character.Life < _character.MaxLife * 0.65f)
            {
                if (_character.TryUseBestHealingPotion())
                    MarkStateDirty();
            }

            if (_torchPlacementTimer > 0)
                _torchPlacementTimer--;

            if (IsUnderground && _torchPlacementTimer <= 0)
            {
                _torchPlacementTimer = 360;
                TryPlacePersonalTorch();
            }

            if (_character.Life < _character.MaxLife)
            {
                _naturalRegenTimer++;
                if (_naturalRegenTimer >= 1800)
                {
                    _character.Life = Math.Min(_character.MaxLife, _character.Life + 1);
                    _naturalRegenTimer = 0;
                }
            }
            else
            {
                _naturalRegenTimer = 0;
            }
        }


        private bool TryPlacePersonalTorch()
        {
            if (_character.TorchCount <= 0)
                return false;

            int centerX = Math.Max(2, Math.Min(Main.maxTilesX - 3, (int)(_player.Center.X / 16f)));
            int bodyY = Math.Max(3, Math.Min(Main.maxTilesY - 3, (int)(_player.position.Y / 16f)));
            if (HasNearbyTorch(centerX, bodyY, 8))
                return false;

            int feetY = Math.Max(3, Math.Min(Main.maxTilesY - 3, (int)((_player.position.Y + _player.height) / 16f)));
            int direction = _player.direction == 0 ? 1 : _player.direction;
            Point[] candidates =
            {
                new Point(centerX + direction, bodyY + 1),
                new Point(centerX - direction, bodyY + 1),
                new Point(centerX, bodyY - 1),
                new Point(centerX + direction, feetY - 1)
            };

            foreach (Point candidate in candidates)
            {
                int x = candidate.X;
                int y = candidate.Y;
                if (x < 1 || y < 1 || x >= Main.maxTilesX - 1 || y >= Main.maxTilesY - 1)
                    continue;
                if (Framing.GetTileSafely(x, y).HasTile)
                    continue;

                if (!WorldGen.PlaceTile(x, y, TileID.Torches, mute: true, forced: false, plr: -1, style: 0))
                    continue;

                Tile placed = Framing.GetTileSafely(x, y);
                if (!placed.HasTile || placed.TileType != TileID.Torches)
                    continue;

                _character.RemoveItem(ItemID.Torch, 1);
                WorldKnowledgeSystem.MarkTileDirty(x, y);
                if (Main.netMode == NetmodeID.Server)
                    NetMessage.SendTileSquare(-1, Math.Max(0, x - 1), Math.Max(0, y - 1), 3, 3);
                MarkStateDirty();
                return true;
            }

            return false;
        }


        private static bool HasNearbyTorch(int centerX, int centerY, int radius)
        {
            for (int x = Math.Max(1, centerX - radius); x <= Math.Min(Main.maxTilesX - 2, centerX + radius); x++)
            {
                for (int y = Math.Max(1, centerY - radius); y <= Math.Min(Main.maxTilesY - 2, centerY + radius); y++)
                {
                    Tile tile = Framing.GetTileSafely(x, y);
                    if (tile.HasTile && tile.TileType == TileID.Torches)
                        return true;
                }
            }
            return false;
        }


        private int FindNearbyResourceDropDirection()
        {
            float bestDistanceSquared = ResourceSearchRange * ResourceSearchRange;
            int direction = 0;

            foreach (Item item in Main.item)
            {
                if (!AgentLootSystem.CanCollectWorldDrop(item, _player, AgentPersonalDrop.BelongsTo))
                    continue;

                float verticalDistance = Math.Abs(item.Center.Y - _player.Center.Y);
                if (verticalDistance > ResourceSearchVerticalRange)
                    continue;

                float distanceSquared = Vector2.DistanceSquared(item.Center, _player.Center);
                if (distanceSquared >= bestDistanceSquared)
                    continue;

                bestDistanceSquared = distanceSquared;
                direction = item.Center.X >= _player.Center.X ? 1 : -1;
                _resourceTargetItemType = item.type;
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


        private void RecordExploration()
        {
            if (_hasLastPosition)
                _distanceTravelled += Vector2.Distance(_player.Center, _lastPosition);

            _lastPosition = _player.Center;
            _hasLastPosition = true;

            _memoryScanTimer++;
            if (_memoryScanTimer < 24)
                return;

            _memoryScanTimer = 0;

            int tileX = Math.Max(0, Math.Min(Main.maxTilesX - 1, (int)(_player.Center.X / 16f)));
            int tileY = Math.Max(0, Math.Min(Main.maxTilesY - 1, (int)((_player.position.Y + _player.height + 4f) / 16f)));

            // Store a coarse world region so the agent can avoid repeatedly choosing
            // directions it has already surveyed.
            int regionX = tileX / RegionWidth;
            int regionY = tileY / RegionHeight;
            if (_character.RecordVisitedRegion(regionX + regionY * 10000))
                MarkStateDirty();

            // Remember the surface material underfoot and nearby ground.
            for (int offset = -2; offset <= 2; offset += 2)
            {
                int sampleX = Math.Max(0, Math.Min(Main.maxTilesX - 1, tileX + offset));
                Tile tile = Framing.GetTileSafely(sampleX, tileY);
                if (tile.HasTile && _character.RecordKnownTile(tile.TileType))
                    MarkStateDirty();
            }
        }


        private void UpdateAutonomousPlan()
        {
            if (_plannerTimer > 0)
            {
                _plannerTimer--;
                return;
            }

            _plannerTimer = 300 + Main.rand.Next(90);
            int currentX = Math.Max(0, Math.Min(Main.maxTilesX - 1, (int)(_player.Center.X / 16f)));
            int currentY = Math.Max(0, Math.Min(Main.maxTilesY - 1, (int)((_player.position.Y + _player.height) / 16f)));
            AgentGoalPlan plan = AgentGoalPlanner.CreatePlan(_character, currentX, currentY, _player, (++_campaignPlanningTurns % 4) == 0);
            if (plan == null)
                return;

            // Preserve the long-term objective before a chest detour or temporary reroute.
            _memory.RememberObjective(plan);
            int preferredLootItem = plan.Goal == AgentGoalType.GatherResource ? plan.GoalItemType : ItemID.None;
            if (plan.Goal != AgentGoalType.DefeatBoss && AgentLootSystem.TryFindNearestLootableChest(
                _character, currentX, currentY, 72, preferredLootItem, out AgentChestTarget chestTarget))
            {
                long chestDx = chestTarget.X - currentX;
                long chestDy = chestTarget.Y - currentY;
                long chestDistance = chestDx * chestDx + chestDy * chestDy;
                long plannedDistance = long.MaxValue;
                if (plan.TargetX >= 0 && plan.TargetY >= 0)
                {
                    long targetDx = plan.TargetX - currentX;
                    long targetDy = plan.TargetY - currentY;
                    plannedDistance = targetDx * targetDx + targetDy * targetDy;
                }

                if (!_memory.IsDeferred(chestTarget.X, chestTarget.Y) &&
                    (chestTarget.ContainsPreferredItem || plannedDistance == long.MaxValue ||
                    chestDistance < plannedDistance * 3L / 4L))
                {
                    plan.Goal = AgentGoalType.FindStructure;
                    plan.GoalItemType = ItemID.None;
                    plan.TargetX = chestTarget.X;
                    plan.TargetY = chestTarget.Y;
                    plan.Summary = "Loot chest at " + chestTarget.X + "," + chestTarget.Y +
                        (chestTarget.ContainsPreferredItem ? " · contains " + Lang.GetItemNameValue(preferredLootItem) : " · useful contents");
                }
            }

            ApplyLearnedRoutePolicy(plan);
            bool changed = _plannedGoalType != plan.Goal ||
                _plannedGoalItemType != plan.GoalItemType ||
                _plannedTargetX != plan.TargetX ||
                _plannedTargetY != plan.TargetY ||
                _goalPlanSummary != plan.Summary;

            _plannedGoalType = plan.Goal;
            _plannedGoalItemType = plan.GoalItemType;
            _plannedTargetX = plan.TargetX;
            _plannedTargetY = plan.TargetY;
            _goalPlanSummary = plan.Summary ?? "No active plan.";
            _character.SetGoal(plan.Goal, plan.GoalItemType, plan.TargetX, plan.TargetY);

            if (_navigationTargetX != _plannedTargetX || _navigationTargetY != _plannedTargetY)
            {
                _navigationRoute.Clear();
                _navigationIndex = 0;
                _navigationRefreshTimer = 0;
                _navigationTargetX = _plannedTargetX;
                _navigationTargetY = _plannedTargetY;
            }
            if (changed)
            {
                _memory.Note("Decision: " + plan.Goal + ". " + _goalPlanSummary);
                MarkStateDirty();
            }
        }


        private int GetGlobalNavigationDirection(out bool shouldJump, out bool shouldDrop)
        {
            shouldJump = false;
            shouldDrop = false;
            if (_plannedTargetX < 0 || _plannedTargetY < 0)
                return 0;

            bool targetChanged = _navigationTargetX != _plannedTargetX ||
                _navigationTargetY != _plannedTargetY;
            if (targetChanged)
            {
                _navigationRoute.Clear();
                _navigationIndex = 0;
                _navigationRefreshTimer = 0;
                _navigationTargetX = _plannedTargetX;
                _navigationTargetY = _plannedTargetY;
            }

            if (_navigationRefreshTimer > 0)
                _navigationRefreshTimer--;

            // A failed search is throttled too. Without this cooldown an unreachable
            // goal could make the full A* search run again on every game tick.
            if (_navigationRefreshTimer <= 0)
            {
                _navigationRoute.Clear();
                _navigationIndex = 0;
                int fromX = Math.Max(0, Math.Min(Main.maxTilesX - 1, (int)(_player.Center.X / 16f)));
                int fromY = Math.Max(0, Math.Min(Main.maxTilesY - 1, (int)((_player.position.Y + _player.height) / 16f)));
                bool routeFound = WorldNavigationSystem.TryFindRoute(
                    fromX, fromY, _plannedTargetX, _plannedTargetY, _navigationRoute, _player);
                _navigationIndex = _navigationRoute.Count > 1 ? 1 : 0;
                _navigationRefreshTimer = routeFound
                    ? (_damageRecoveryTimer > 0 ? 30 : 180)
                    : 90;
                _navigationTargetX = _plannedTargetX;
                _navigationTargetY = _plannedTargetY;
                if (routeFound)
                {
                    _navigationBlockedAttempts = 0;
                    _memory.RouteFound(_plannedTargetX, _plannedTargetY);
                }
                else if (_plannedGoalType != AgentGoalType.DefeatBoss && _memory.RouteFailed(_plannedTargetX, _plannedTargetY))
                    _plannerTimer = 0;
            }

            int currentX = (int)(_player.Center.X / 16f);
            int currentY = (int)((_player.position.Y + _player.height) / 16f);
            while (_navigationIndex < _navigationRoute.Count)
            {
                Point waypoint = _navigationRoute[_navigationIndex];
                if (Math.Abs(waypoint.X - currentX) <= 2 && Math.Abs(waypoint.Y - currentY) <= 3)
                    _navigationIndex++;
                else
                    break;
            }

            if (_navigationIndex >= _navigationRoute.Count)
                return Math.Abs(_plannedTargetX - currentX) > 3
                    ? Math.Sign(_plannedTargetX - currentX)
                    : 0;

            Point next = _navigationRoute[_navigationIndex];
            int deltaX = next.X - currentX;
            int deltaY = next.Y - currentY;
            if (deltaY < -3)
                shouldJump = true;
            if (deltaY > 3 && IsStandingOnPlatform())
                shouldDrop = true;
            if (deltaX != 0)
                return Math.Sign(deltaX);

            if (deltaY > 3)
            {
                for (int i = _navigationIndex + 1; i < _navigationRoute.Count; i++)
                {
                    int laterDeltaX = _navigationRoute[i].X - currentX;
                    if (laterDeltaX != 0)
                        return Math.Sign(laterDeltaX);
                }
            }
            return 0;
        }


        private void RunExplorationBrain()
        {
            if (!_defensiveStateMachine.IsDefending)
            {
                UpdateResourceTarget();
                UpdateCaveTarget();
                UpdateOreTarget();
            }

            int direction = _ai[1] == 0f
                ? (_player.direction == 0 ? 1 : _player.direction)
                : Math.Sign(_ai[1]);
            bool routeJump = false;
            bool routeDrop = false;

            if (HasCombatTarget && (_combatApproach != 0 || _combatHold))
            {
                if (_combatApproach != 0) direction = _combatApproach;
                _ai[0] = 0f;
            }
            else if (_resourceSearchDirection != 0)
            {
                // Collect loose materials before continuing exploration.
                _character.SetGoal(AgentGoalType.GatherResource, _resourceTargetItemType);
                direction = _resourceSearchDirection;
                _ai[0] = 0f;
            }
            else if (_oreTargetDirection != 0)
            {
                _character.SetGoal(AgentGoalType.GatherResource, _oreTargetItemType);
                direction = _oreTargetDirection;
                _ai[0] = 0f;
            }
            else if (!IsUnderground && _caveTargetDirection != 0)
            {
                if (_plannedGoalType == AgentGoalType.ExploreWorld)
                    _character.SetGoal(AgentGoalType.ExploreWorld);
                direction = _caveTargetDirection;
                _ai[0] = 0f;
            }
            else
            {
                bool hasGlobalTarget = (_plannedGoalType == AgentGoalType.GatherResource ||
                    _plannedGoalType == AgentGoalType.FindStructure ||
                    _plannedGoalType == AgentGoalType.CraftUpgrade ||
                    _plannedGoalType == AgentGoalType.PrepareForBoss ||
                    _plannedGoalType == AgentGoalType.DefeatBoss) &&
                    _plannedTargetX >= 0 && _plannedTargetY >= 0;
                if (hasGlobalTarget)
                {
                    int routeDirection = GetGlobalNavigationDirection(out routeJump, out routeDrop);
                    if (routeDirection != 0)
                        direction = routeDirection;
                    _ai[0] = 0f;
                }
                else
                {
                    if (_plannedGoalType == AgentGoalType.ExploreWorld)
                        _character.SetGoal(AgentGoalType.ExploreWorld);

                    if (_ai[3] <= 0f)
                        _ai[3] = Main.rand.Next(MinDecisionTime, MaxDecisionTime);
                    _ai[0]++;
                    if (_ai[0] >= _ai[3])
                    {
                        _ai[0] = 0f;
                        _ai[3] = Main.rand.Next(MinDecisionTime, MaxDecisionTime);
                        direction = ChooseLessExploredDirection(direction);
                        _ai[2]++;
                        MarkStateDirty();
                    }
                }
            }

            Vector2 feetProbe = _player.position + new Vector2(2f, _player.height);
            bool grounded = _collideY || Collision.SolidCollision(feetProbe, _player.width - 4, 4);
            int currentY = (int)((_player.position.Y + _player.height) / 16f);
            int currentX = (int)(_player.Center.X / 16f);
            int currentRisk = WorldNavigationSystem.GetTraversalRiskPenalty(currentX, currentY, _player);
            int forwardRisk = WorldNavigationSystem.GetTraversalRiskPenalty(currentX + direction * 2, currentY, _player);
            int reverseRisk = WorldNavigationSystem.GetTraversalRiskPenalty(currentX - direction * 2, currentY, _player);

            // Avoid stepping into a known hazard even when a local exploration
            // choice or an older route points straight through it.
            if (forwardRisk >= WorldNavigationSystem.CriticalHazardPenalty &&
                reverseRisk + 150 < forwardRisk)
            {
                direction *= -1;
                routeJump = true;
                routeDrop = false;
                _navigationRoute.Clear();
                _navigationIndex = 0;
                _navigationRefreshTimer = 0;
                MarkStateDirty();
            }

            // When already inside a hazardous cell, bias movement toward the
            // safer side and request an upward escape where Player controls allow it.
            if (currentRisk >= WorldNavigationSystem.CriticalHazardPenalty)
            {
                int leftRisk = WorldNavigationSystem.GetTraversalRiskPenalty(currentX - 2, currentY, _player);
                int rightRisk = WorldNavigationSystem.GetTraversalRiskPenalty(currentX + 2, currentY, _player);
                if (leftRisk < rightRisk && leftRisk < currentRisk)
                    direction = -1;
                else if (rightRisk < leftRisk && rightRisk < currentRisk)
                    direction = 1;

                routeJump = true;
                routeDrop = false;
                _playerJumpRequested = true;
                MarkStateDirty();
            }

            int currentNpcRisk = WorldNavigationSystem.GetHostileNpcThreatPenalty(
                currentX, currentY, _player);
            int forwardNpcRisk = WorldNavigationSystem.GetHostileNpcThreatPenalty(
                currentX + direction * 2, currentY, _player);
            int reverseNpcRisk = WorldNavigationSystem.GetHostileNpcThreatPenalty(
                currentX - direction * 2, currentY, _player);
            int leftNpcRisk = WorldNavigationSystem.GetHostileNpcThreatPenalty(
                currentX - 2, currentY, _player);
            int rightNpcRisk = WorldNavigationSystem.GetHostileNpcThreatPenalty(
                currentX + 2, currentY, _player);

            bool hasNearbyNpcThreat =
                currentNpcRisk >= WorldNavigationSystem.HostileNpcThreatPenalty ||
                forwardNpcRisk >= WorldNavigationSystem.HostileNpcThreatPenalty ||
                reverseNpcRisk >= WorldNavigationSystem.HostileNpcThreatPenalty;
            int preferredDefensiveDirection = direction;
            if (hasNearbyNpcThreat)
            {
                preferredDefensiveDirection = WorldNavigationSystem.SelectHostileNpcEvadeDirection(
                    direction, currentNpcRisk, forwardNpcRisk, reverseNpcRisk,
                    leftNpcRisk, rightNpcRisk);
            }

            bool shouldEnterRetreat = WorldNavigationSystem.ShouldEnterDefensiveRetreat(
                _character.Life, _character.MaxLife, currentNpcRisk,
                forwardNpcRisk, reverseNpcRisk);
            if (shouldEnterRetreat)
            {
                preferredDefensiveDirection =
                    WorldNavigationSystem.SelectDefensiveRetreatDirection(
                        direction, forwardNpcRisk, reverseNpcRisk);
            }

            bool needsLaneAssessment =
                hasNearbyNpcThreat || _defensiveStateMachine.IsDefending;
            bool leftLaneSafe = true;
            bool rightLaneSafe = true;
            int safeVerticalDirection = 0;
            if (needsLaneAssessment)
            {
                leftLaneSafe = IsSafeDefensiveLane(-1, currentX, currentY, grounded);
                rightLaneSafe = IsSafeDefensiveLane(1, currentX, currentY, grounded);
                safeVerticalDirection = GetSafeDefensiveVerticalDirection(
                    currentX, currentY, grounded);
            }

            AgentDefensiveDecision defensiveDecision = _defensiveStateMachine.Update(
                direction,
                _character.Life,
                _character.MaxLife,
                hasNearbyNpcThreat,
                preferredDefensiveDirection,
                leftLaneSafe,
                rightLaneSafe,
                safeVerticalDirection);

            bool defensiveActive = defensiveDecision.IsDefending;
            bool defensiveHoldPosition = defensiveDecision.HoldPosition;
            bool defensiveVerticalMovement = defensiveActive &&
                defensiveDecision.VerticalDirection != 0;

            if (defensiveDecision.EnteredDefensiveState)
            {
                // A defensive state owns movement until its timer expires. Drop
                // stale exploration goals once, on state entry, not every tick.
                int replanDelay = defensiveDecision.State == AgentDefensiveState.Retreating
                    ? AgentDefensiveStateMachine.RetreatDurationTicks
                    : AgentDefensiveStateMachine.EvadeCommitTicks;
                _navigationRoute.Clear();
                _navigationIndex = 0;
                _navigationRefreshTimer = 0;
                _navigationTargetX = -1;
                _navigationTargetY = -1;
                _plannedTargetX = -1;
                _plannedTargetY = -1;
                _plannedGoalType = AgentGoalType.ExploreWorld;
                _plannedGoalItemType = ItemID.None;
                _plannerTimer = Math.Max(_plannerTimer, replanDelay);
                _resourceSearchDirection = 0;
                _oreTargetDirection = 0;
                _caveTargetDirection = 0;
                _mineTargetX = -1;
                _mineTargetY = -1;
                _mineProgress = 0;
                _mineRequiredTicks = 0;
                _character.SetGoal(AgentGoalType.ExploreWorld);
                MarkStateDirty();
            }

            if (defensiveActive)
            {
                direction = defensiveDecision.Direction;
                routeJump = false;
                routeDrop = false;
                _playerJumpRequested = false;
                if (defensiveDecision.VerticalDirection < 0)
                {
                    _playerUpRequested = true;
                }
                else if (defensiveDecision.VerticalDirection > 0)
                {
                    if (IsNearRope())
                        _playerDownRequested = true;
                    else if (grounded && IsStandingOnPlatform() &&
                        HasSafeDropAt(currentX, currentY))
                    {
                        // This is a validated one-way-platform descent, not a jump
                        // toward a threat. Keep it separate from ordinary jumps.
                        _playerDownRequested = true;
                        _playerJumpRequested = true;
                    }
                }
                _navigationRoute.Clear();
                _navigationIndex = 0;
                _navigationRefreshTimer = 0;
            }

            if (_collideX)
                _stuckTimer++;
            else
            {
                _stuckTimer = 0;
                _navigationBlockedAttempts = 0;
            }

            bool mining = false;
            if (_stuckTimer >= 45 && defensiveActive)
            {
                _stuckTimer = 0;
                _defensiveStateMachine.ForceHolding();
                defensiveHoldPosition = true;
            }
            else if (_stuckTimer >= 45)
            {
                if (grounded && IsUnderground && TryMineAhead(direction))
                {
                    mining = true;
                    _stuckTimer = 0;
                }
                else
                {
                    WorldNavigationSystem.RecordNavigationFailure(currentX + direction * 2, currentY);
                    direction *= -1;
                    _playerJumpRequested = true;
                    _stuckTimer = 0;
                    _ai[0] = 0f;
                    _navigationRoute.Clear();
                    _navigationIndex = 0;
                    _navigationRefreshTimer = 0;
                    _navigationBlockedAttempts++;
                    if (_plannedGoalType != AgentGoalType.DefeatBoss &&
                        _memory.RouteFailed(_plannedTargetX, _plannedTargetY))
                        _plannerTimer = 0;

                    // After several failed approaches, stop insisting on the same
                    // non-boss target and let the planner choose a safer nearby goal.
                    if (_navigationBlockedAttempts >= 3 &&
                        _plannedGoalType != AgentGoalType.DefeatBoss)
                    {
                        _plannedGoalType = AgentGoalType.ExploreWorld;
                        _plannedGoalItemType = ItemID.None;
                        _plannedTargetX = -1;
                        _plannedTargetY = -1;
                        _navigationTargetX = -1;
                        _navigationTargetY = -1;
                        _plannerTimer = Math.Min(_plannerTimer, 90);
                        _character.SetGoal(AgentGoalType.ExploreWorld);
                        _goalPlanSummary = "Route blocked repeatedly; scouting a safer approach.";
                        _navigationBlockedAttempts = 0;
                    }
                    MarkStateDirty();
                }
            }
            else if (grounded && !defensiveActive)
            {
                if (routeJump)
                {
                    _playerJumpRequested = true;
                    if (!_player.mount.Active && (_player.wingTime <= 0f || _player.wings <= 0))
                        TryLaunchGrapple(direction, _plannedTargetY - currentY);
                }

                if (routeDrop && IsStandingOnPlatform())
                {
                    _playerDownRequested = true;
                    _playerJumpRequested = true;
                }

                bool wallAhead = HasWallAhead(direction);
                if (wallAhead && TryOpenDoor(direction))
                {
                    _playerIntentVelocity = Vector2.Zero;
                }
                else if (wallAhead && IsUnderground && TryMineAhead(direction))
                {
                    mining = true;
                }
                else if (!HasGroundAhead(direction))
                {
                    // The native Player follows Terraria's normal gravity and collision rules.
                    if (!HasSafeDropAhead(direction))
                    {
                        direction *= -1;
                        _ai[0] = 0f;
                        MarkStateDirty();
                    }
                }
                else if (wallAhead)
                {
                    _playerJumpRequested = true;
                }
            }

            // Evaluate rope intent outside grounded-only obstacle handling:
            // a Player attached to a rope must keep climbing while airborne.
            if (!defensiveHoldPosition)
            {
                int ropeDirection = GetRopeTraversalDirection(currentY);
                if (ropeDirection < 0)
                    _playerUpRequested = true;
                else if (ropeDirection > 0)
                    _playerDownRequested = true;
            }

            _player.direction = direction;
            _ai[1] = direction;
            if (mining)
                _playerUseItemRequested = true;
            if (routeJump && !_collideY && (_player.wingTime > 0f || _player.rocketTime > 0))
                _playerJumpRequested = true;
            _playerIntentVelocity = new Vector2(
                mining || _doorActionTimer > 0 || defensiveHoldPosition ||
                (_combatHold && !defensiveActive && currentRisk < WorldNavigationSystem.CriticalHazardPenalty) ||
                defensiveVerticalMovement
                    ? 0f
                    : direction * WalkSpeed,
                0f);
        }


        private int GetSafeDefensiveVerticalDirection(
            int currentX, int currentY, bool grounded)
        {
            bool nearRope = IsNearRope();
            bool canClimbUp = nearRope &&
                IsSafeDefensiveVerticalOffset(currentX, currentY, -2);
            bool canClimbDown = nearRope &&
                IsSafeDefensiveVerticalOffset(currentX, currentY, 2);
            bool canDropThroughPlatform = grounded && IsStandingOnPlatform() &&
                HasSafeDropAt(currentX, currentY);

            if (canClimbUp && canClimbDown)
            {
                int upNpcRisk = WorldNavigationSystem.GetHostileNpcThreatPenalty(
                    currentX, currentY - 2, _player);
                int downNpcRisk = WorldNavigationSystem.GetHostileNpcThreatPenalty(
                    currentX, currentY + 2, _player);
                if (upNpcRisk <= downNpcRisk)
                    return -1;
                return 1;
            }

            if (canClimbUp)
                return -1;
            if (canClimbDown || canDropThroughPlatform)
                return 1;

            return 0;
        }


        private bool IsSafeDefensiveVerticalOffset(
            int currentX, int currentY, int verticalTileOffset)
        {
            int targetFeetY = currentY + verticalTileOffset;
            if (targetFeetY < 3 || targetFeetY >= Main.maxTilesY - 1)
                return false;

            Vector2 targetPosition = _player.position +
                new Vector2(0f, verticalTileOffset * 16f);
            if (Collision.SolidCollision(
                targetPosition, _player.width, _player.height))
                return false;

            int terrainRisk = WorldNavigationSystem.GetTraversalRiskPenalty(
                currentX, targetFeetY, _player);
            if (terrainRisk >= WorldNavigationSystem.CriticalHazardPenalty)
                return false;

            int npcRisk = WorldNavigationSystem.GetHostileNpcThreatPenalty(
                currentX, targetFeetY, _player);
            return npcRisk < WorldNavigationSystem.HostileNpcThreatPenalty;
        }


        private bool IsSafeDefensiveLane(
            int laneDirection, int currentX, int currentY, bool grounded)
        {
            int laneX = currentX + laneDirection * 2;
            int terrainRisk = WorldNavigationSystem.GetTraversalRiskPenalty(
                laneX, currentY, _player);
            int npcRisk = WorldNavigationSystem.GetHostileNpcThreatPenalty(
                laneX, currentY, _player);
            if (terrainRisk >= WorldNavigationSystem.CriticalHazardPenalty ||
                npcRisk >= WorldNavigationSystem.HostileNpcThreatPenalty)
                return false;

            if (!grounded)
                return true;

            if (HasWallAhead(laneDirection))
                return false;

            return HasGroundAhead(laneDirection) || HasSafeDropAhead(laneDirection);
        }


        private int CountKnownRegionsAhead(int direction)
        {
            int currentTileX = Math.Max(0, Math.Min(Main.maxTilesX - 1, (int)(_player.Center.X / 16f)));
            int currentTileY = Math.Max(0, Math.Min(Main.maxTilesY - 1, (int)(_player.Center.Y / 16f)));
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
                    if (_character.HasVisitedRegion(regionX + regionY * 10000))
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
            Vector2 probe = _player.position + new Vector2(
                direction > 0 ? _player.width + 2f : -6f,
                5f
            );

            return Collision.SolidCollision(probe, 4, _player.height - 10);
        }


        private bool HasGroundAhead(int direction)
        {
            Vector2 probe = _player.position + new Vector2(
                direction > 0 ? _player.width + 1f : -7f,
                _player.height + 2f
            );

            return Collision.SolidCollision(probe, 6, 8);
        }


    }
}
