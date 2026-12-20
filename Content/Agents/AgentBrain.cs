using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using OriaAI.Content.Agents;
using OriaAI.Content.Systems;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace OriaAI.Content.Agents
{
    /// <summary>
    /// Autonomous decision and progression state attached to one independent
    /// Terraria Player object. This is a plain C# controller, not an entity.
    /// </summary>
    public sealed class AgentBrain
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
        private const int MaxSafeDropDepth = 18;
        private const int DirtMiningTicks = 36;
        private const int StoneMiningTicks = 58;
        private const int OreMiningTicks = 66;

        private AgentCharacter _character = new AgentCharacter();
        private readonly AgentPlayerAvatar _player;
        private Vector2 _playerPhysicalVelocity;
        private Vector2 _playerIntentVelocity;
        private bool _playerJumpRequested;
        private Vector2 _lastPosition;
        private bool _hasLastPosition;
        private float _distanceTravelled;
        private int _memoryScanTimer;
        private int _stuckTimer;
        private int _navigationBlockedAttempts;
        private int _damageRecoveryTimer;
        private int _resourceSearchTimer;
        private int _resourceSearchDirection;
        private int _resourceTargetItemType;
        private int _caveSearchTimer;
        private int _caveTargetDirection;
        private int _oreSearchTimer;
        private int _oreTargetDirection;
        private int _oreTargetItemType;
        private int _mineTargetX = -1;
        private int _mineTargetY = -1;
        private int _mineProgress;
        private int _mineRequiredTicks;
        private int _tilesMined;
        private int _oresMined;
        private int _plannerTimer;
        private AgentGoalType _plannedGoalType = AgentGoalType.ExploreWorld;
        private int _plannedGoalItemType = ItemID.None;
        private int _plannedTargetX = -1;
        private int _plannedTargetY = -1;
        private string _goalPlanSummary = "Plan is being initialized.";
        private readonly List<Point> _navigationRoute = new List<Point>();
        private int _navigationIndex;
        private int _navigationRefreshTimer;
        private int _navigationTargetX = -1;
        private int _navigationTargetY = -1;
        private int _torchPlacementTimer;
        private int _craftingTimer;
        private int _chestLootTimer;
        private int _bossAttackTimer;
        private int _bossNavigationRefresh;
        private Vector2 _lastNetworkPosition;
        private bool _hasNetworkPosition;
        private bool _isKnockedOut;
        private int _recoveryTimer;
        private int _lastKnownPlayerLife = -1;
        private int _naturalRegenTimer;

        private readonly float[] _ai = new float[4];
        private bool _collideX;
        private bool _collideY;
        private bool _stateDirty = true;
        private bool _playerDownRequested;
        private bool _playerUpRequested;
        private bool _playerUseItemRequested;
        private int _doorActionTimer;
        private int _buffPotionTimer;
        private int _buffSyncTimer;
        private int _mountRetryTimer;
        private int _grappleCooldown;

        public AgentCharacter Character => _character;
        public AgentPlayerAvatar PlayerAvatar => _player;
        public Vector2 PlayerPhysicalVelocity => _playerPhysicalVelocity;
        public Vector2 PlayerIntentVelocity => _playerIntentVelocity;
        public bool PlayerJumpRequested => _playerJumpRequested;
        public bool IsKnockedOut => _isKnockedOut;
        public int InventoryItemCount => _character.InventoryItemCount;
        public int TerrainTypesDiscovered => _character.KnownTileTypeCount;
        public int VisitedRegions => _character.VisitedRegionCount;
        public int PickaxePower => _character.BestPickaxePower;
        public string PickaxeName => _character.BestPickaxeName;
        public int DistanceTravelledTiles => (int)(_distanceTravelled / 16f);
        public int DirectionChanges => (int)_ai[2];
        public int TilesMined => _tilesMined;
        public int OresMined => _oresMined;
        public int DepthTiles => Math.Max(0, (int)(_player.Center.Y / 16f - Main.worldSurface));
        public bool IsUnderground => _player.Center.Y / 16f > Main.worldSurface + 8.0;
        public string CurrentActivity => _mineProgress > 0
            ? "Mining"
            : (_navigationRoute.Count > _navigationIndex ? "Navigating" : (IsUnderground ? "Cave exploring" : "Surface scouting"));
        public string GoalPlanSummary => _goalPlanSummary;
        public string NavigationStatus => _plannedTargetX >= 0
            ? (_navigationRoute.Count > _navigationIndex
                ? "Global route · " + (_navigationRoute.Count - _navigationIndex) + " waypoints"
                : "Global target · " + _plannedTargetX + "," + _plannedTargetY)
            : "Local exploration";
        public string SurvivalStatus => (_isKnockedOut
            ? "Downed · recovery " + Math.Max(0, _recoveryTimer / 60) + "s"
            : "Life " + _character.Life + "/" + _character.MaxLife) +
            " · gear " + _character.GetEquipmentSummary() +
            " (" + _character.EquippedDefense + " defence) · torches " + _character.TorchCount +
            " · healing " + _character.HealingPotionCount +
            " · chests " + _character.SearchedChestCount;

        public AgentBrain(AgentPlayerAvatar player)
        {
            _player = player ?? throw new ArgumentNullException(nameof(player));
        }

        public void SetInitialDirection(int direction)
        {
            _player.direction = direction < 0 ? -1 : 1;
            _ai[1] = _player.direction;
        }

        public void InitializeCharacter(string name, Vector2 spawnPosition)
        {
            _character = new AgentCharacter(name);
            _isKnockedOut = false;
            _recoveryTimer = 0;
            _player.name = string.IsNullOrWhiteSpace(_character.Name) ? "Explorer" : _character.Name;
            _player.position = spawnPosition;
            _player.velocity = Vector2.Zero;
            _player.width = 20;
            _player.height = 42;
            _player.direction = _player.direction == 0 ? 1 : _player.direction;
            _player.active = true;
            _player.dead = false;
            _player.ghost = false;
            _player.hostile = false;
            _player.team = 0;
            _player.lavaImmune = false;
            _playerPhysicalVelocity = Vector2.Zero;
            _playerIntentVelocity = Vector2.Zero;
            _playerJumpRequested = false;
            _lastKnownPlayerLife = -1;
            ApplyCharacterVitalsToPlayer();
            _player.SynchronizeCharacter(_character);
            _hasLastPosition = false;
            _hasNetworkPosition = false;
            _playerDownRequested = false;
            _playerUpRequested = false;
            _playerUseItemRequested = false;
            _doorActionTimer = 0;
            _buffPotionTimer = 0;
            _buffSyncTimer = 0;
            _mountRetryTimer = 0;
            _grappleCooldown = 0;
            MarkStateDirty();
        }

        private void MarkStateDirty()
        {
            _stateDirty = true;
        }

        public bool ConsumeDirtyState()
        {
            bool dirty = _stateDirty;
            _stateDirty = false;
            return dirty;
        }

        private void BeginKnockout()
        {
            if (_isKnockedOut)
                return;

            _isKnockedOut = true;
            _recoveryTimer = 360;
            _character.Life = 0;
            _character.SetGoal(AgentGoalType.Recover);
            _player.velocity = Vector2.Zero;
            _player.active = false;
            _player.dead = false;
            _player.statLife = 0;
            _lastKnownPlayerLife = 0;
            _goalPlanSummary = "Agent is downed. Recovering before continuing its own plan.";
            _playerPhysicalVelocity = Vector2.Zero;
            _playerIntentVelocity = Vector2.Zero;
            _playerJumpRequested = false;
            _player.SetAgentControls(Vector2.Zero, false, false, false, false);
            MarkStateDirty();
        }

        public void PostPlayerUpdate()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || _isKnockedOut)
                return;

            if (_player.CaptureCharacterState(_character))
                MarkStateDirty();
            if (_player.CaptureExtendedPlayerState())
                MarkStateDirty();

            int maximumLife = Math.Max(1, _player.statLifeMax2);
            int maximumMana = Math.Max(0, _player.statManaMax2);
            _character.EffectiveMaxLife = maximumLife;
            _character.EffectiveMaxMana = maximumMana;

            if (_player.dead || _player.statLife <= 0)
            {
                RegisterDamageHazard();
                BeginKnockout();
                return;
            }

            int playerLife = Math.Max(1, Math.Min(maximumLife, _player.statLife));
            int playerMana = Math.Max(0, Math.Min(maximumMana, _player.statMana));
            bool vitalsChanged = playerLife != _character.Life || playerMana != _character.Mana;
            if (playerLife < _character.Life)
            {
                _character.RecordDamage(_character.Life - playerLife);
                RegisterDamageHazard();
            }
            else if (playerLife > _character.Life)
                _character.Life = playerLife;

            _character.Mana = playerMana;
            _character.Life = playerLife;
            _lastKnownPlayerLife = playerLife;
            _player.statLife = playerLife;
            if (vitalsChanged)
                MarkStateDirty();

            if (!_hasNetworkPosition ||
                Vector2.DistanceSquared(_player.position, _lastNetworkPosition) >= 64f)
            {
                _lastNetworkPosition = _player.position;
                _hasNetworkPosition = true;
                MarkStateDirty();
            }

            _playerPhysicalVelocity = _player.velocity;
            if (_buffSyncTimer++ >= 60)
            {
                _buffSyncTimer = 0;
                for (int i = 0; i < _player.buffType.Length; i++)
                {
                    if (_player.buffType[i] > 0 && _player.buffTime[i] > 0)
                    {
                        MarkStateDirty();
                        break;
                    }
                }
            }
            _collideX = Math.Abs(_playerIntentVelocity.X) > 0.05f &&
                Math.Abs(_player.velocity.X) < 0.1f;
            Vector2 feetProbe = _player.position + new Vector2(2f, _player.height);
            _collideY = Math.Abs(_player.velocity.Y) < 0.1f &&
                Collision.SolidCollision(feetProbe, _player.width - 4, 4);
        }

        private void SyncCharacterVitalsFromPlayer()
        {
            int maximumLife = Math.Max(1, _player.statLifeMax2);
            int maximumMana = Math.Max(0, _player.statManaMax2);
            _character.EffectiveMaxLife = maximumLife;
            _character.EffectiveMaxMana = maximumMana;
            int currentLife = Math.Max(0, Math.Min(maximumLife, _player.statLife));
            int currentMana = Math.Max(0, Math.Min(maximumMana, _player.statMana));
            bool vitalsChanged = currentLife != _character.Life || currentMana != _character.Mana;
            if (vitalsChanged)
                MarkStateDirty();
            if (currentLife < _character.Life)
            {
                _character.RecordDamage(_character.Life - currentLife);
                RegisterDamageHazard();
            }
            else if (currentLife > _character.Life)
                _character.Life = currentLife;

            if (currentLife <= 0 || _player.dead)
            {
                BeginKnockout();
                return;
            }

            _character.Life = currentLife;
            _character.Mana = currentMana;
            _lastKnownPlayerLife = currentLife;
        }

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

        private void SynchronizePlayerVitalsFromCharacter()
        {
            _player.statLifeMax = Math.Max(1, _character.MaxLife);
            _player.statManaMax = Math.Max(0, _character.MaxMana);
            _player.statLife = _isKnockedOut
                ? 0
                : Math.Max(1, Math.Min(_character.EffectiveMaxLife, _character.Life));
            _player.statMana = Math.Max(0, Math.Min(_character.EffectiveMaxMana, _character.Mana));
            _player.dead = false;
        }

        private void ApplyCharacterVitalsToPlayer()
        {
            int maximumLife = Math.Max(1, _character.EffectiveMaxLife);
            _character.Life = Math.Max(1, Math.Min(maximumLife, _character.Life));
            _player.statLifeMax = Math.Max(1, _character.MaxLife);
            _player.statManaMax = Math.Max(0, _character.MaxMana);
            _player.statLife = _character.Life;
            _player.statMana = _character.Mana;
            _player.dead = false;
            _lastKnownPlayerLife = _player.statLife;
        }

        public void TickRecovery()
        {
            if (!_isKnockedOut || Main.netMode == NetmodeID.MultiplayerClient)
                return;

            _player.velocity = Vector2.Zero;
            _player.SetAgentControls(Vector2.Zero, false);
            if (_recoveryTimer > 0)
                _recoveryTimer--;
            if (_recoveryTimer > 0)
                return;

            _player.position = FindSafeRespawnPosition();
            _character.Life = Math.Max(1, _character.EffectiveMaxLife / 2);
            _character.Mana = Math.Max(0, _character.EffectiveMaxMana / 2);
            _isKnockedOut = false;
            _player.dead = false;
            _player.active = true;
            ApplyCharacterVitalsToPlayer();
            _player.SynchronizeCharacter(_character);
            _player.velocity = Vector2.Zero;
            _playerPhysicalVelocity = Vector2.Zero;
            _playerIntentVelocity = Vector2.Zero;
            _playerJumpRequested = false;
            _lastKnownPlayerLife = _player.statLife;
            _character.SetGoal(AgentGoalType.ExploreWorld);
            _goalPlanSummary = "Recovered at world spawn with half health; personal inventory and progression preserved.";
            _plannerTimer = 0;
            _navigationRoute.Clear();
            _navigationIndex = 0;
            _navigationTargetX = -1;
            _navigationRefreshTimer = 0;
            MarkStateDirty();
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

        public void UpdateAI()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                _player.SetAgentControls(Vector2.Zero, false, false, false, false);
                return;
            }

            if (_isKnockedOut)
            {
                _playerIntentVelocity = Vector2.Zero;
                _playerJumpRequested = false;
                _playerDownRequested = false;
                _playerUpRequested = false;
                _playerUseItemRequested = false;
                _playerPhysicalVelocity = Vector2.Zero;
                TickRecovery();
                return;
            }

            SyncCharacterVitalsFromPlayer();
            if (_isKnockedOut)
                return;

            if (AgentPlayerManager.IsPaused)
            {
                _playerIntentVelocity = Vector2.Zero;
                _playerJumpRequested = false;
                _playerDownRequested = false;
                _playerUpRequested = false;
                _playerUseItemRequested = false;
                _playerPhysicalVelocity = Vector2.Zero;
                _player.SetAgentControls(Vector2.Zero, false, false, false, false);
                return;
            }

            _playerDownRequested = false;
            _playerUpRequested = false;
            _playerUseItemRequested = false;
            if (_doorActionTimer > 0) _doorActionTimer--;
            if (_buffPotionTimer > 0) _buffPotionTimer--;
            if (_mountRetryTimer > 0) _mountRetryTimer--;
            if (_grappleCooldown > 0) _grappleCooldown--;
            if (_damageRecoveryTimer > 0) _damageRecoveryTimer--;

            UpdateAgentBuffTimers();
            TryUseBuffPotion();
            TryMountForTravel();
            RecordExploration();
            CollectNearbyResourceDrops();
            if (_chestLootTimer > 0)
                _chestLootTimer--;
            if (_chestLootTimer <= 0)
            {
                _chestLootTimer = 12;
                int chestLooted = AgentLootSystem.LootNearbyChests(_character, _player, 6);
                if (chestLooted > 0)
                {
                    _character.TryAutoEquipBest();
                    _plannerTimer = 0;
                    _navigationRoute.Clear();
                    _chestLootTimer = 3;
                    MarkStateDirty();
                }
            }

            UpdateSurvival();
            ApplyCharacterVitalsToPlayer();
            UpdateAutonomousPlan();
            UpdateCraftingBrain();
            UpdateBossCombat();
            _playerJumpRequested = false;
            RunExplorationBrain();
            _player.SynchronizeCharacter(_character);
            _player.SetAgentControls(
                _playerIntentVelocity,
                _playerJumpRequested,
                _playerDownRequested,
                _playerUpRequested,
                _playerUseItemRequested);
        }

        private void UpdateAgentBuffTimers()
        {
            for (int i = 0; i < _player.buffType.Length && i < _player.buffTime.Length; i++)
            {
                int buffType = _player.buffType[i];
                if (buffType <= 0 || _player.buffTime[i] <= 0)
                    continue;

                bool doesNotDecrease = buffType < BuffID.Sets.TimeLeftDoesNotDecrease.Length &&
                    BuffID.Sets.TimeLeftDoesNotDecrease[buffType];
                if (doesNotDecrease)
                    continue;

                _player.buffTime[i]--;
                if (_player.buffTime[i] <= 0)
                    _player.ClearBuff(buffType);
            }
        }

        private void TryUseBuffPotion()
        {
            if (_buffPotionTimer > 0 || _isKnockedOut)
                return;

            _buffPotionTimer = 180;
            for (int slot = 0; slot < AgentCharacter.InventorySlotCount; slot++)
            {
                AgentItemStack stored = _character.GetInventorySlot(slot);
                if (stored.IsEmpty || stored.ItemType <= ItemID.None ||
                    stored.ItemType >= ItemLoader.ItemCount)
                    continue;

                Item sample = ContentSamples.ItemsByType[stored.ItemType];
                if (sample == null || !sample.consumable || sample.buffType <= 0 ||
                    sample.buffTime < 60 || sample.healLife > 0 || sample.healMana > 0 ||
                    sample.buffType >= Main.debuff.Length || Main.debuff[sample.buffType] ||
                    Array.IndexOf(_player.buffType, sample.buffType) >= 0)
                    continue;

                if (slot != 0)
                    _character.MoveInventorySlot(slot, 0);

                _player.SynchronizeCharacter(_character);
                Item heldItem = _player.inventory[0];
                if (heldItem == null || heldItem.IsAir || heldItem.type != stored.ItemType)
                    continue;

                if (ItemLoader.UseItem(heldItem, _player) == false)
                    continue;

                if (Array.IndexOf(_player.buffType, sample.buffType) < 0)
                    _player.AddBuff(sample.buffType, sample.buffTime, quiet: true);

                if (ItemLoader.ConsumeItem(heldItem, _player))
                    _character.RemoveItem(stored.ItemType, 1);

                _player.SynchronizeCharacter(_character);
                MarkStateDirty();
                break;
            }
        }

        private void TryMountForTravel()
        {
            if (_mountRetryTimer > 0 || _player.mount.Active || IsUnderground ||
                _player.wet || _player.dead)
                return;

            _mountRetryTimer = 300;
            for (int slot = 0; slot < AgentCharacter.InventorySlotCount && slot < _player.inventory.Length; slot++)
            {
                Item item = _player.inventory[slot];
                if (item == null || item.IsAir || item.stack <= 0 || item.mountType < 0 ||
                    item.mountType >= MountID.Count || MountID.Sets.Cart[item.mountType])
                    continue;

                _player.mount.SetMount(item.mountType, _player);
                if (_player.mount.Active)
                {
                    MarkStateDirty();
                    return;
                }
            }
        }

        private bool EnsureHotbarItem(int itemType)
        {
            int slot = _character.FindInventorySlot(itemType);
            if (slot < 0)
                return false;

            if (slot > 0)
                _character.MoveInventorySlot(slot, 0);
            return true;
        }

        private bool IsStandingOnPlatform()
        {
            int tileY = Math.Max(1, Math.Min(Main.maxTilesY - 2,
                (int)((_player.position.Y + _player.height + 1f) / 16f)));
            int left = Math.Max(1, Math.Min(Main.maxTilesX - 2, (int)(_player.position.X / 16f)));
            int right = Math.Max(1, Math.Min(Main.maxTilesX - 2, (int)((_player.position.X + _player.width - 1f) / 16f)));

            for (int x = left; x <= right; x++)
            {
                Tile tile = Framing.GetTileSafely(x, tileY);
                if (tile.HasUnactuatedTile && tile.TileType < TileID.Sets.Platforms.Length &&
                    TileID.Sets.Platforms[tile.TileType])
                    return true;
            }

            return false;
        }

        private bool IsNearRope()
        {
            if (Main.tileRope == null)
                return false;

            int centerX = (int)(_player.Center.X / 16f);
            int topY = Math.Max(1, (int)(_player.position.Y / 16f) - 1);
            int bottomY = Math.Min(Main.maxTilesY - 2,
                (int)((_player.position.Y + _player.height) / 16f) + 1);

            for (int x = Math.Max(1, centerX - 1); x <= Math.Min(Main.maxTilesX - 2, centerX + 1); x++)
            {
                for (int y = topY; y <= bottomY; y++)
                {
                    Tile tile = Framing.GetTileSafely(x, y);
                    if (tile.HasTile && tile.TileType < Main.tileRope.Length &&
                        Main.tileRope[tile.TileType])
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Returns -1 to climb up, 1 to climb down, or 0 when no vertical
        /// rope movement is needed. Rope traversal cannot depend on grounded:
        /// an attached Player is normally not grounded.
        /// </summary>
        private int GetRopeTraversalDirection(int currentY)
        {
            if (_plannedTargetY < 0 || !IsNearRope())
                return 0;

            if (_plannedTargetY < currentY - 2)
                return -1;

            if (_plannedTargetY > currentY + 2)
                return 1;

            return 0;
        }

        private bool TryOpenDoor(int direction)
        {
            if (_doorActionTimer > 0)
                return false;

            int frontX = direction > 0
                ? (int)((_player.position.X + _player.width + 2f) / 16f)
                : (int)((_player.position.X - 2f) / 16f);
            int topY = (int)(_player.position.Y / 16f);
            int feetY = (int)((_player.position.Y + _player.height) / 16f);

            for (int y = Math.Max(1, topY - 1); y <= Math.Min(Main.maxTilesY - 2, feetY); y++)
            {
                int x = frontX;
                if (x < 1 || x >= Main.maxTilesX - 1)
                    continue;

                Tile tile = Framing.GetTileSafely(x, y);
                if (!tile.HasTile || !TileLoader.IsClosedDoor(tile))
                    continue;

                ushort closedType = tile.TileType;
                WorldGen.OpenDoor(x, y, direction);
                Tile opened = Framing.GetTileSafely(x, y);
                if (opened.HasTile && opened.TileType == closedType)
                {
                    WorldGen.OpenDoor(x, y, -direction);
                    opened = Framing.GetTileSafely(x, y);
                }

                if (opened.HasTile && opened.TileType == closedType)
                    continue;

                _doorActionTimer = 24;
                MarkStateDirty();
                if (Main.netMode == NetmodeID.Server)
                    NetMessage.SendTileSquare(-1, x, y, 4);
                return true;
            }

            return false;
        }

        private bool TryLaunchGrapple(int direction, int targetDeltaY)
        {
            if (_grappleCooldown > 0 || _player.mount.Active)
                return false;

            foreach (Projectile activeProjectile in Main.projectile)
            {
                if (!activeProjectile.active || activeProjectile.owner != _player.whoAmI ||
                    activeProjectile.type < 0 || activeProjectile.type >= Main.projHook.Length)
                    continue;

                if (Main.projHook[activeProjectile.type])
                    return false;
            }

            Item hookItem = null;
            for (int i = 0; i < AgentCharacter.InventorySlotCount && i < _player.inventory.Length; i++)
            {
                Item candidate = _player.inventory[i];
                if (candidate == null || candidate.IsAir || candidate.stack <= 0 ||
                    candidate.shoot <= ProjectileID.None || candidate.shoot >= Main.projHook.Length ||
                    !Main.projHook[candidate.shoot])
                    continue;

                hookItem = candidate;
                break;
            }

            if (hookItem == null)
                return false;

            Vector2 origin = _player.MountedCenter;
            float targetOffsetY = targetDeltaY < -5 ? -260f : (targetDeltaY > 5 ? 220f : -120f);
            Vector2 target = origin + new Vector2((direction < 0 ? -1f : 1f) * 300f, targetOffsetY);
            Vector2 aim = target - origin;
            if (aim.LengthSquared() < 1f)
                return false;

            Vector2 velocity = Vector2.Normalize(aim) * Math.Max(6f, hookItem.shootSpeed);
            int projectileIndex = Projectile.NewProjectile(
                _player.GetSource_FromThis(),
                origin,
                velocity,
                hookItem.shoot,
                0,
                hookItem.knockBack,
                _player.whoAmI);

            if (projectileIndex < 0 || projectileIndex >= Main.maxProjectiles)
                return false;

            Projectile hook = Main.projectile[projectileIndex];
            hook.friendly = true;
            hook.hostile = false;
            hook.netUpdate = true;
            _grappleCooldown = 90;
            MarkStateDirty();
            return true;
        }

        private void SavePlayerBuffs(TagCompound tag)
        {
            var values = new List<int>();
            for (int i = 0; i < _player.buffType.Length && i < _player.buffTime.Length; i++)
            {
                if (_player.buffType[i] <= 0 || _player.buffTime[i] <= 0)
                    continue;

                values.Add(_player.buffType[i]);
                values.Add(_player.buffTime[i]);
            }

            tag["playerBuffs"] = values;
        }

        private void LoadPlayerBuffs(TagCompound tag)
        {
            Array.Clear(_player.buffType, 0, _player.buffType.Length);
            Array.Clear(_player.buffTime, 0, _player.buffTime.Length);
            if (!tag.ContainsKey("playerBuffs"))
                return;

            IList<int> values = tag.GetList<int>("playerBuffs");
            for (int i = 0; i + 1 < values.Count; i += 2)
            {
                int buffType = values[i];
                int buffTime = values[i + 1];
                if (buffType <= 0 || buffType >= BuffLoader.BuffCount || buffTime <= 0)
                    continue;

                _player.AddBuff(buffType, buffTime, quiet: true);
            }
        }

        private void WritePlayerBuffs(BinaryWriter writer)
        {
            int count = Math.Min(byte.MaxValue, Math.Min(_player.buffType.Length, _player.buffTime.Length));
            writer.Write((byte)count);
            for (int i = 0; i < count; i++)
            {
                writer.Write(_player.buffType[i]);
                writer.Write(_player.buffTime[i]);
            }
        }

        private void ReadPlayerBuffs(BinaryReader reader)
        {
            Array.Clear(_player.buffType, 0, _player.buffType.Length);
            Array.Clear(_player.buffTime, 0, _player.buffTime.Length);
            int count = reader.ReadByte();
            for (int i = 0; i < count; i++)
            {
                int buffType = reader.ReadInt32();
                int buffTime = reader.ReadInt32();
                if (i >= _player.buffType.Length || i >= _player.buffTime.Length ||
                    buffType < 0 || buffType >= BuffLoader.BuffCount || buffTime <= 0)
                    continue;

                _player.buffType[i] = buffType;
                _player.buffTime[i] = buffTime;
            }
        }

        private static bool IsResourceItem(int itemType)
        {
            return AgentLootSystem.IsUsefulItemType(itemType);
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

        private static bool IsMineableTunnelTile(ushort tileType)
        {
            return tileType == TileID.Dirt || tileType == TileID.Stone;
        }

        private static int GetRequiredPickaxePower(ushort tileType)
        {
            if (tileType == TileID.Dirt) return 0;
            if (tileType == TileID.Demonite || tileType == TileID.Crimtane) return 55;
            if (tileType == TileID.Hellstone || tileType == TileID.Ebonstone || tileType == TileID.Crimstone) return 65;
            if (tileType == TileID.Cobalt || tileType == TileID.Palladium) return 100;
            if (tileType == TileID.Mythril || tileType == TileID.Orichalcum) return 110;
            if (tileType == TileID.Adamantite || tileType == TileID.Titanium) return 150;
            if (tileType == TileID.Chlorophyte) return 200;
            return GetOreItemForTile(tileType) > 0 || tileType == TileID.Stone ? 35 : 0;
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
                        if (tile.HasUnactuatedTile &&
                            (Main.tileSolid[tile.TileType] || Main.tileSolidTop[tile.TileType]))
                        {
                            shaftIsClear = false;
                            break;
                        }
                    }
                }

                if (shaftIsClear && WorldNavigationSystem.IsSafeLandingAt(centerTileX, landingY, _player))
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

        private bool TryMineAhead(int direction)
        {
            int frontX = direction > 0
                ? (int)((_player.position.X + _player.width + 1f) / 16f)
                : (int)((_player.position.X - 1f) / 16f);
            int topY = (int)(_player.position.Y / 16f);
            int targetX = frontX;
            int targetY = -1;
            int oreItem = 0;

            // Prefer an ore tile in the character's body-height column; preserve furniture and containers.
            int[] rowOrder = { topY + 1, topY, topY + 2 };
            foreach (int y in rowOrder)
            {
                if (targetX < 1 || targetX >= Main.maxTilesX - 1 || y < 1 || y >= Main.maxTilesY - 1)
                    continue;

                Tile tile = Framing.GetTileSafely(targetX, y);
                if (!tile.HasTile)
                    continue;

                int foundOre = GetOreItemForTile(tile.TileType);
                if (foundOre > 0)
                {
                    targetY = y;
                    oreItem = foundOre;
                    break;
                }

                if (targetY < 0 && IsMineableTunnelTile(tile.TileType))
                    targetY = y;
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
                _character.BestPickaxePower < GetRequiredPickaxePower(target.TileType))
                return false;

            if (_mineTargetX != targetX || _mineTargetY != targetY)
            {
                _mineTargetX = targetX;
                _mineTargetY = targetY;
                if (currentOreItem > ItemID.None)
                    _character.SetGoal(AgentGoalType.GatherResource, currentOreItem, targetX, targetY);
                _mineProgress = 0;
                int pickaxePower = Math.Max(35, _character.BestPickaxePower);
                int baseMiningTicks = currentOreItem > 0
                    ? OreMiningTicks
                    : (target.TileType == TileID.Dirt ? DirtMiningTicks : StoneMiningTicks);
                _mineRequiredTicks = Math.Max(12, baseMiningTicks * 35 / pickaxePower);
            }

            EnsureHotbarItem(_character.BestPickaxeItemType);
            _playerUseItemRequested = true;
            _mineProgress++;
            _playerIntentVelocity = Vector2.Zero;
            _stuckTimer = 0;

            if (_mineProgress >= _mineRequiredTicks)
            {
                // Server-side tile mining creates the ordinary world drop for this agent to collect.
                WorldGen.KillTile(targetX, targetY, fail: false, effectOnly: false, noItem: false);
                Tile afterMining = Framing.GetTileSafely(targetX, targetY);

                if (!afterMining.HasTile)
                {
                    _tilesMined++;
                    if (currentOreItem > 0)
                        _oresMined++;

                    if (Main.netMode == NetmodeID.Server)
                        NetMessage.SendTileSquare(-1, Math.Max(0, targetX - 1), Math.Max(0, targetY - 1), 3, 3);

                    _resourceSearchTimer = 0;
                    MarkStateDirty();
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
            Rectangle hitbox = _player.Hitbox;
            bool collectedAnything = false;

            foreach (Item item in Main.item)
            {
                if (!AgentLootSystem.CanCollectWorldDrop(item) || !hitbox.Intersects(item.Hitbox))
                    continue;

                int collected = _character.TryAddItem(item.type, item.stack, (byte)item.prefix);
                if (collected <= 0)
                    continue;

                item.stack -= collected;
                if (item.stack <= 0)
                    item.TurnToAir();

                if (Main.netMode == NetmodeID.Server)
                    NetMessage.SendData(MessageID.SyncItem, number: item.whoAmI);
                collectedAnything = true;
            }

            if (collectedAnything)
            {
                _character.TryAutoEquipBest();
                MarkStateDirty();
            }
        }

        private void UpdateCraftingBrain()
        {
            if (_craftingTimer > 0)
            {
                _craftingTimer--;
                return;
            }

            _craftingTimer = 45;
            if ((_plannedGoalType != AgentGoalType.CraftUpgrade &&
                 _plannedGoalType != AgentGoalType.PrepareForBoss) ||
                _plannedGoalItemType <= ItemID.None)
                return;

            int tileX = Math.Max(0, Math.Min(Main.maxTilesX - 1, (int)(_player.Center.X / 16f)));
            int tileY = Math.Max(0, Math.Min(Main.maxTilesY - 1, (int)((_player.position.Y + _player.height) / 16f)));
            AgentCraftResult result = AgentCraftingSystem.TryCraftDependencyStep(
                _character, _plannedGoalItemType, tileX, tileY);

            if (result.Kind == AgentCraftResultKind.Crafted || result.Kind == AgentCraftResultKind.StationPlaced)
            {
                if (result.Kind == AgentCraftResultKind.Crafted)
                    _character.TryAutoEquipBest();
                _goalPlanSummary = result.Summary;
                _plannerTimer = 0;
                _navigationRoute.Clear();
                MarkStateDirty();
            }
            else if (result.Kind == AgentCraftResultKind.MissingMaterials)
            {
                _goalPlanSummary = result.Summary ?? "Gather materials for a required crafting station.";
                _plannerTimer = 0;
                MarkStateDirty();
            }
            else if (result.Kind == AgentCraftResultKind.NeedsStation &&
                result.StationX >= 0 && result.StationY >= 0)
            {
                _plannedTargetX = result.StationX;
                _plannedTargetY = result.StationY;
                _navigationTargetX = -1;
                _navigationRefreshTimer = 0;
                _goalPlanSummary = result.Summary;
                MarkStateDirty();
            }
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
                if (!AgentLootSystem.CanCollectWorldDrop(item))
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

        public string GetStoredResourceSummary() => _character.GetInventorySummary();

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
            AgentGoalPlan plan = AgentGoalPlanner.CreatePlan(_character, currentX, currentY, _player);
            if (plan == null)
                return;

            int preferredLootItem = plan.Goal == AgentGoalType.GatherResource ? plan.GoalItemType : ItemID.None;
            if (AgentLootSystem.TryFindNearestLootableChest(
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

                if (chestTarget.ContainsPreferredItem || plannedDistance == long.MaxValue ||
                    chestDistance < plannedDistance * 3L / 4L)
                {
                    plan.Goal = AgentGoalType.FindStructure;
                    plan.GoalItemType = ItemID.None;
                    plan.TargetX = chestTarget.X;
                    plan.TargetY = chestTarget.Y;
                    plan.Summary = "Loot chest at " + chestTarget.X + "," + chestTarget.Y +
                        (chestTarget.ContainsPreferredItem ? " · contains " + Lang.GetItemNameValue(preferredLootItem) : " · useful contents");
                }
            }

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
                MarkStateDirty();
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
                    _navigationBlockedAttempts = 0;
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

        private void UpdateBossCombat()
                {
                    if (_bossAttackTimer > 0)
                        _bossAttackTimer--;
        
                    int tileX = Math.Max(0, Math.Min(Main.maxTilesX - 1, (int)(_player.Center.X / 16f)));
                    int tileY = Math.Max(0, Math.Min(Main.maxTilesY - 1, (int)((_player.position.Y + _player.height) / 16f)));
                    if (!AgentBossProgressionSystem.TryFindActiveBoss(tileX, tileY, out NPC boss))
                        return;
        
                    int targetX = (int)(boss.Center.X / 16f);
                    int targetY = (int)(boss.Center.Y / 16f);
                    if (_bossNavigationRefresh > 0)
                        _bossNavigationRefresh--;
        
                    if (_plannedGoalType != AgentGoalType.DefeatBoss ||
                        _plannedGoalItemType != boss.type || _bossNavigationRefresh <= 0)
                    {
                        _plannedGoalType = AgentGoalType.DefeatBoss;
                        _plannedGoalItemType = boss.type;
                        _plannedTargetX = targetX;
                        _plannedTargetY = targetY;
                        _navigationTargetX = -1;
                        _navigationRefreshTimer = 0;
                        _bossNavigationRefresh = 45;
                        _goalPlanSummary = "Engaging " + Lang.GetNPCNameValue(boss.type) + ".";
                        _character.SetGoal(AgentGoalType.DefeatBoss, boss.type, targetX, targetY);
                        MarkStateDirty();
                    }
        
                    if (_bossAttackTimer > 0 || boss.dontTakeDamage || boss.immortal)
                        return;
        
                    int weaponType = _character.GetBestWeaponItemType(preferRanged: true);
                    if (weaponType <= ItemID.None || weaponType >= ItemLoader.ItemCount)
                        return;

            EnsureHotbarItem(weaponType);
            // Boss shots are server-spawned below; do not invoke ItemCheck a second time
            // and risk running an item's custom UseItem hook in addition to that shot.

            Item weapon = ContentSamples.ItemsByType[weaponType];
                    if (weapon == null || weapon.damage <= 0)
                        return;
        
                    Vector2 toBoss = boss.Center - _player.Center;
                    float distance = toBoss.Length();
                    int cooldown = Math.Max(18, Math.Min(90, weapon.useTime > 0 ? weapon.useTime : 30));
        
                    if (weapon.shoot > ProjectileID.None)
                    {
                        if (distance > 1200f)
                            return;
                        if (!_character.TryConsumeAmmoForWeapon(weaponType, out int projectileType, out int bonusDamage))
                            return;
        
                        Vector2 velocity = distance > 0.1f
                            ? Vector2.Normalize(toBoss) * Math.Max(6f, weapon.shootSpeed)
                            : Vector2.UnitX * Math.Max(6f, weapon.shootSpeed);
                        int damage = Math.Max(1, weapon.damage + bonusDamage);
                        int projectileIndex = Projectile.NewProjectile(
                            _player.GetSource_FromThis(), _player.Center, velocity, projectileType,
                            damage, weapon.knockBack, _player.whoAmI);
        
                        if (projectileIndex >= 0 && projectileIndex < Main.maxProjectiles)
                        {
                            Projectile projectile = Main.projectile[projectileIndex];
                            projectile.friendly = true;
                            projectile.hostile = false;
                            projectile.netUpdate = true;
                            _bossAttackTimer = cooldown;
                        }
                    }
                    else if (distance <= 56f)
                    {
                        var hit = new NPC.HitInfo
                        {
                            Damage = Math.Max(1, weapon.damage),
                            Knockback = weapon.knockBack,
                            HitDirection = _player.direction == 0 ? 1 : _player.direction,
                            Crit = false
                        };
                        boss.StrikeNPC(hit);
                        _bossAttackTimer = cooldown;
                    }
                }

        private void RunExplorationBrain()
        {
            UpdateResourceTarget();
            UpdateCaveTarget();
            UpdateOreTarget();

            int direction = _ai[1] == 0f
                ? (_player.direction == 0 ? 1 : _player.direction)
                : Math.Sign(_ai[1]);
            bool routeJump = false;
            bool routeDrop = false;

            if (_resourceSearchDirection != 0)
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

            if (_collideX)
                _stuckTimer++;
            else
            {
                _stuckTimer = 0;
                _navigationBlockedAttempts = 0;
            }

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
                    WorldNavigationSystem.RecordNavigationFailure(currentX + direction * 2, currentY);
                    direction *= -1;
                    _playerJumpRequested = true;
                    _stuckTimer = 0;
                    _ai[0] = 0f;
                    _navigationRoute.Clear();
                    _navigationIndex = 0;
                    _navigationRefreshTimer = 0;
                    _navigationBlockedAttempts++;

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
            else if (grounded)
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
            int ropeDirection = GetRopeTraversalDirection(currentY);
            if (ropeDirection < 0)
                _playerUpRequested = true;
            else if (ropeDirection > 0)
                _playerDownRequested = true;

            _player.direction = direction;
            _ai[1] = direction;
            if (mining)
                _playerUseItemRequested = true;
            if (routeJump && !_collideY && (_player.wingTime > 0f || _player.rocketTime > 0))
                _playerJumpRequested = true;
            _playerIntentVelocity = new Vector2(mining || _doorActionTimer > 0 ? 0f : direction * WalkSpeed, 0f);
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

        public TagCompound Save()
        {
            var tag = new TagCompound
            {
                ["agentCharacter"] = _character.Save(),
                ["agentName"] = _character.Name ?? "Explorer",
                ["direction"] = _player.direction,
                ["decisionTimer"] = (int)_ai[0],
                ["routeChanges"] = (int)_ai[2],
                ["nextDecision"] = (int)_ai[3],
                ["distanceTravelled"] = _distanceTravelled,
                ["tilesMined"] = _tilesMined,
                ["oresMined"] = _oresMined,
                ["bossAttackTimer"] = _bossAttackTimer,
                ["bossNavigationRefresh"] = _bossNavigationRefresh,
                ["grappleCooldown"] = _grappleCooldown,
                ["knockedOut"] = _isKnockedOut,
                ["recoveryTimer"] = _recoveryTimer,
                ["playerX"] = _player.position.X,
                ["playerY"] = _player.position.Y,
                ["velocityX"] = _player.velocity.X,
                ["velocityY"] = _player.velocity.Y,
                ["playerMana"] = _player.statMana
            };
            SavePlayerBuffs(tag);
            _player.SaveExtendedPlayerState(tag);
            return tag;
        }

        public void Load(TagCompound tag)
        {
            if (tag == null)
                return;

            string name = tag.ContainsKey("agentName") ? tag.GetString("agentName") : "Explorer";
            _character = new AgentCharacter(string.IsNullOrWhiteSpace(name) ? "Explorer" : name);
            if (tag.ContainsKey("agentCharacter"))
                _character.Load(tag.GetCompound("agentCharacter"));
            else
            {
                if (tag.ContainsKey("resourceStock"))
                {
                    IList<int> stock = tag.GetList<int>("resourceStock");
                    for (int i = 0; i + 1 < stock.Count; i += 2)
                        _character.TryAddItem(stock[i], stock[i + 1]);
                }

                if (tag.ContainsKey("knownTerrainTypes"))
                {
                    string saved = tag.GetString("knownTerrainTypes");
                    foreach (string value in saved.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                        if (int.TryParse(value, out int tileType))
                            _character.RecordKnownTile(tileType);
                }

                if (tag.ContainsKey("visitedRegions"))
                {
                    string saved = tag.GetString("visitedRegions");
                    foreach (string value in saved.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                        if (int.TryParse(value, out int region))
                            _character.RecordVisitedRegion(region);
                }
            }

            _player.name = _character.Name;
            LoadPlayerBuffs(tag);
            if (tag.ContainsKey("direction"))
                _player.direction = tag.GetInt("direction") < 0 ? -1 : 1;
            if (tag.ContainsKey("decisionTimer"))
                _ai[0] = tag.GetInt("decisionTimer");
            if (tag.ContainsKey("routeChanges"))
                _ai[2] = tag.GetInt("routeChanges");
            if (tag.ContainsKey("nextDecision"))
                _ai[3] = tag.GetInt("nextDecision");
            if (tag.ContainsKey("distanceTravelled"))
                _distanceTravelled = tag.GetFloat("distanceTravelled");
            _tilesMined = tag.ContainsKey("tilesMined") ? Math.Max(0, tag.GetInt("tilesMined")) : 0;
            _oresMined = tag.ContainsKey("oresMined") ? Math.Max(0, tag.GetInt("oresMined")) : 0;
            _bossAttackTimer = tag.ContainsKey("bossAttackTimer") ? Math.Max(0, tag.GetInt("bossAttackTimer")) : 0;
            _bossNavigationRefresh = tag.ContainsKey("bossNavigationRefresh") ? Math.Max(0, tag.GetInt("bossNavigationRefresh")) : 0;
            _grappleCooldown = tag.ContainsKey("grappleCooldown") ? Math.Max(0, tag.GetInt("grappleCooldown")) : 0;
            _isKnockedOut = tag.ContainsKey("knockedOut") && tag.GetBool("knockedOut");
            _recoveryTimer = tag.ContainsKey("recoveryTimer") ? Math.Max(0, tag.GetInt("recoveryTimer")) : 0;
            _player.position = new Vector2(
                tag.ContainsKey("playerX") ? tag.GetFloat("playerX") : Main.spawnTileX * 16f,
                tag.ContainsKey("playerY") ? tag.GetFloat("playerY") : Main.spawnTileY * 16f);
            _player.velocity = new Vector2(
                tag.ContainsKey("velocityX") ? tag.GetFloat("velocityX") : 0f,
                tag.ContainsKey("velocityY") ? tag.GetFloat("velocityY") : 0f);
            _hasLastPosition = false;
            _hasNetworkPosition = false;
            _playerPhysicalVelocity = _player.velocity;
            _playerIntentVelocity = Vector2.Zero;
            _playerJumpRequested = false;
            _playerDownRequested = false;
            _playerUpRequested = false;
            _playerUseItemRequested = false;
            _lastKnownPlayerLife = _character.Life;
            _player.active = !_isKnockedOut;
            _player.dead = false;
            ApplyCharacterVitalsToPlayer();
            _player.SynchronizeCharacter(_character);
            _player.LoadExtendedPlayerState(tag);
            MarkStateDirty();
        }

        public void WriteNetState(BinaryWriter writer)
        {
            _character.WriteNetState(writer);
            writer.Write(_player.position.X);
            writer.Write(_player.position.Y);
            writer.Write(_player.velocity.X);
            writer.Write(_player.velocity.Y);
            writer.Write(_player.direction);
            writer.Write(_player.statLife);
            writer.Write(_player.statMana);
            writer.Write(_tilesMined);
            writer.Write(_oresMined);
            writer.Write(_goalPlanSummary ?? string.Empty);
            writer.Write(_plannedTargetX);
            writer.Write(_plannedTargetY);
            writer.Write((byte)_plannedGoalType);
            writer.Write(_plannedGoalItemType);
            writer.Write(_isKnockedOut);
            writer.Write(_recoveryTimer);
            writer.Write(_distanceTravelled);
            writer.Write(_ai[0]);
            writer.Write(_ai[1]);
            writer.Write(_ai[2]);
            writer.Write(_ai[3]);
            writer.Write(_grappleCooldown);
            WritePlayerBuffs(writer);
            _player.WriteExtendedPlayerNetState(writer);
        }

        public void ReadNetState(BinaryReader reader)
        {
            _character.ReadNetState(reader);
            _player.position = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            _player.velocity = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            _lastNetworkPosition = _player.position;
            _hasNetworkPosition = true;
            _player.direction = reader.ReadInt32() < 0 ? -1 : 1;
            _player.statLife = Math.Max(0, reader.ReadInt32());
            _player.statMana = Math.Max(0, reader.ReadInt32());
            _tilesMined = Math.Max(0, reader.ReadInt32());
            _oresMined = Math.Max(0, reader.ReadInt32());
            _goalPlanSummary = reader.ReadString();
            _plannedTargetX = reader.ReadInt32();
            _plannedTargetY = reader.ReadInt32();
            _plannedGoalType = (AgentGoalType)reader.ReadByte();
            _plannedGoalItemType = reader.ReadInt32();
            _isKnockedOut = reader.ReadBoolean();
            _recoveryTimer = Math.Max(0, reader.ReadInt32());
            _distanceTravelled = Math.Max(0f, reader.ReadSingle());
            _ai[0] = reader.ReadSingle();
            _ai[1] = reader.ReadSingle();
            _ai[2] = reader.ReadSingle();
            _ai[3] = reader.ReadSingle();
            _grappleCooldown = Math.Max(0, reader.ReadInt32());
            ReadPlayerBuffs(reader);
            _player.ReadExtendedPlayerNetState(reader);
            _player.name = _character.Name;
            _player.active = !_isKnockedOut;
            _player.dead = false;
            _player.SynchronizeCharacter(_character);
            MarkStateDirty();
        }
    }

}
