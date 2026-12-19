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
using Microsoft.Xna.Framework.Graphics;

namespace OriaAI.Content.NPCs
{
    /// <summary>
    /// Autonomous explorer that surveys cave entrances, descends through safe
    /// openings, mines reachable ore tiles and stores collected drops in the
    /// agent's own persistent player-like inventory.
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
            ItemID.ChlorophyteOre
        };

        private AgentCharacter _character = new AgentCharacter();
        private readonly AgentPlayerAvatar _playerAvatar = new AgentPlayerAvatar();
        private Vector2 _playerPhysicalVelocity;
        private Vector2 _playerIntentVelocity;
        private bool _playerJumpRequested;
        private Vector2 _lastPosition;
        private bool _hasLastPosition;
        private float _distanceTravelled;
        private int _memoryScanTimer;
        private int _stuckTimer;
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
        private int _bossAttackTimer;
        private int _bossNavigationRefresh;
        private int _chestLootTimer;
        private bool _isKnockedOut;
        private int _recoveryTimer;
        private int _lastKnownNpcLife = -1;
        private int _naturalRegenTimer;

        public AgentCharacter Character => _character;
        public AgentPlayerAvatar PlayerAvatar => _playerAvatar;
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
        public int DirectionChanges => (int)NPC.ai[2];
        public int TilesMined => _tilesMined;
        public int OresMined => _oresMined;
        public int DepthTiles => Math.Max(0, (int)(NPC.Center.Y / 16f - Main.worldSurface));
        public bool IsUnderground => NPC.Center.Y / 16f > Main.worldSurface + 8.0;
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

        public void InitializeCharacter(string name)
        {
            _character = new AgentCharacter(name);
            _isKnockedOut = false;
            _recoveryTimer = 0;
            NPC.lifeMax = Math.Max(1, _character.MaxLife);
            NPC.life = Math.Max(1, _character.Life);
            NPC.defense = _character.EquippedDefense;
            NPC.dontTakeDamage = false;
            NPC.lavaImmune = false;
            _lastKnownNpcLife = NPC.life;
            NPC.GivenName = _character.Name;
            _playerAvatar.Synchronize(_character, NPC, _isKnockedOut);
            NPC.netUpdate = true;
        }

        // Fallback texture when the native Player renderer cannot obtain a free slot.
        public override string Texture => $"Terraria/Images/NPC_{NPCID.Guide}";

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            if (Main.dedServ)
                return true;

            _playerAvatar.Synchronize(_character, NPC, _isKnockedOut);
            return !AgentPlayerWorldSystem.DrawPlayerAvatar(_playerAvatar);
        }

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = Main.npcFrameCount[NPCID.Guide];
            NPCID.Sets.SpawnsWithCustomName[Type] = true;
        }

        public override void SetDefaults()
        {
            NPC.width = 20;
            NPC.height = 42;
            NPC.damage = 0;
            NPC.defense = 0;
            NPC.lifeMax = 100;
            NPC.friendly = true;
            NPC.dontTakeDamage = false;
            NPC.knockBackResist = 0.35f;
            NPC.aiStyle = -1;
            // The NPC is a persistent/network shell. Player.Update owns physical movement.
            NPC.noGravity = true;
            NPC.noTileCollide = true;
            NPC.value = 0f;
            NPC.npcSlots = 0f;
            NPC.netAlways = true;
            NPC.lavaImmune = false;
            _isKnockedOut = false;
            _recoveryTimer = 0;
            _lastKnownNpcLife = -1;
            _naturalRegenTimer = 0;
            _playerPhysicalVelocity = Vector2.Zero;
            _playerIntentVelocity = Vector2.Zero;
            _playerJumpRequested = false;
        }

        // A saved explorer is kept in the world rather than despawning at a distance.
        public override bool NeedSaving() => true;
        public override bool CheckActive() => false;

        public override bool CheckDead()
        {
            BeginKnockout();
            return false;
        }

        private void BeginKnockout()
        {
            if (_isKnockedOut)
                return;

            _isKnockedOut = true;
            _recoveryTimer = 360;
            _character.Life = 0;
            _character.SetGoal(AgentGoalType.Recover);
            NPC.life = 1;
            NPC.dontTakeDamage = true;
            NPC.velocity = Vector2.Zero;
            _lastKnownNpcLife = 1;
            _goalPlanSummary = "Agent is downed. Recovering before continuing its own plan.";
            _playerAvatar.dead = true;
            _playerAvatar.statLife = 0;
            _playerPhysicalVelocity = Vector2.Zero;
            _playerIntentVelocity = Vector2.Zero;
            _playerJumpRequested = false;
            NPC.netUpdate = true;
        }

        public void CapturePlayerAvatarState(AgentPlayerAvatar avatar)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || avatar == null || _isKnockedOut)
                return;

            int maximumLife = Math.Max(1, avatar.statLifeMax2);
            int maximumMana = Math.Max(0, avatar.statManaMax2);
            _character.EffectiveMaxLife = maximumLife;
            _character.EffectiveMaxMana = maximumMana;

            if (avatar.dead || avatar.statLife <= 0)
            {
                BeginKnockout();
                return;
            }

            int playerLife = Math.Max(1, Math.Min(maximumLife, avatar.statLife));
            if (playerLife < _character.Life)
                _character.RecordDamage(_character.Life - playerLife);
            else if (playerLife > _character.Life)
                _character.Life = playerLife;

            _character.Mana = Math.Max(0, Math.Min(maximumMana, avatar.statMana));
            bool npcHealthChanged = NPC.life != playerLife || NPC.lifeMax != maximumLife;
            NPC.lifeMax = maximumLife;
            NPC.life = playerLife;
            NPC.defense = Math.Max(0, _character.EquippedDefense);
            _lastKnownNpcLife = playerLife;
            avatar.statLife = playerLife;
            if (npcHealthChanged)
                NPC.netUpdate = true;
        }

        public void CapturePlayerAvatarMovement(AgentPlayerAvatar avatar)
        {
            if (avatar == null || _isKnockedOut)
                return;

            Vector2 newNpcPosition = new Vector2(
                avatar.position.X + (avatar.width - NPC.width) * 0.5f,
                avatar.position.Y + avatar.height - NPC.height);
            bool moved = Vector2.DistanceSquared(NPC.position, newNpcPosition) > 0.5f;

            NPC.position = newNpcPosition;
            NPC.velocity = avatar.velocity;
            NPC.direction = avatar.direction == 0 ? 1 : avatar.direction;
            NPC.spriteDirection = NPC.direction;
            NPC.collideX = Math.Abs(_playerIntentVelocity.X) > 0.05f &&
                Math.Abs(avatar.velocity.X) < 0.1f;
            Vector2 feetProbe = avatar.position + new Vector2(2f, avatar.height);
            NPC.collideY = Math.Abs(avatar.velocity.Y) < 0.1f &&
                Collision.SolidCollision(feetProbe, avatar.width - 4, 4);
            NPC.rotation = avatar.fullRotation;
            _playerPhysicalVelocity = avatar.velocity;

            if (moved && Main.netMode != NetmodeID.MultiplayerClient)
                NPC.netUpdate = true;
        }

        private void SynchronizePlayerVitalsFromCharacter()
        {
            _playerAvatar.statLifeMax = Math.Max(1, _character.MaxLife);
            _playerAvatar.statLifeMax2 = Math.Max(_playerAvatar.statLifeMax, _character.EffectiveMaxLife);
            _playerAvatar.statLife = _isKnockedOut
                ? 0
                : Math.Max(1, Math.Min(_character.EffectiveMaxLife, _character.Life));
            _playerAvatar.statManaMax = Math.Max(0, _character.MaxMana);
            _playerAvatar.statManaMax2 = Math.Max(_playerAvatar.statManaMax, _character.EffectiveMaxMana);
            _playerAvatar.statMana = Math.Max(0, Math.Min(_character.EffectiveMaxMana, _character.Mana));
            _playerAvatar.dead = _isKnockedOut;
        }

        private void SyncCharacterVitalsFromNpc()
        {
            int maximumLife = Math.Max(1, _character.EffectiveMaxLife);
            NPC.lifeMax = maximumLife;
            NPC.defense = Math.Max(0, _character.EquippedDefense);
            if (_lastKnownNpcLife < 0)
                _lastKnownNpcLife = NPC.life;

            int currentLife = Math.Max(0, Math.Min(maximumLife, NPC.life));
            if (currentLife < _lastKnownNpcLife)
                _character.RecordDamage(_lastKnownNpcLife - currentLife);
            else if (currentLife > _lastKnownNpcLife)
                _character.Life = currentLife;

            _character.Life = Math.Max(1, Math.Min(maximumLife, currentLife));
            _lastKnownNpcLife = currentLife;
        }

        private void ApplyCharacterVitalsToNpc()
        {
            int maximumLife = Math.Max(1, _character.EffectiveMaxLife);
            _character.Life = Math.Max(1, Math.Min(maximumLife, _character.Life));
            NPC.lifeMax = maximumLife;
            NPC.defense = Math.Max(0, _character.EquippedDefense);
            NPC.life = _character.Life;
            _lastKnownNpcLife = NPC.life;
            SynchronizePlayerVitalsFromCharacter();
        }

        private void UpdateKnockoutRecovery()
        {
            NPC.velocity = Vector2.Zero;
            NPC.dontTakeDamage = true;
            if (_recoveryTimer > 0)
                _recoveryTimer--;
            if (_recoveryTimer > 0)
                return;

            NPC.position = FindSafeRespawnPosition();
            _character.Life = Math.Max(1, _character.EffectiveMaxLife / 2);
            NPC.lifeMax = Math.Max(1, _character.EffectiveMaxLife);
            NPC.life = _character.Life;
            NPC.defense = Math.Max(0, _character.EquippedDefense);
            NPC.dontTakeDamage = false;
            NPC.velocity = Vector2.Zero;
            _lastKnownNpcLife = NPC.life;
            _isKnockedOut = false;
            _character.SetGoal(AgentGoalType.ExploreWorld);
            _goalPlanSummary = "Recovered at world spawn with half health; personal inventory and progression preserved.";
            _plannerTimer = 0;
            _navigationRoute.Clear();
            _navigationIndex = 0;
            _navigationTargetX = -1;
            _navigationRefreshTimer = 0;
            NPC.netUpdate = true;
        }

        private Vector2 FindSafeRespawnPosition()
        {
            int spawnX = Math.Max(4, Math.Min(Main.maxTilesX - 5, Main.spawnTileX));
            int spawnY = Math.Max(5, Math.Min(Main.maxTilesY - 5, Main.spawnTileY));
            for (int radius = 0; radius <= 12; radius++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    if (radius > 0 && Math.Abs(dx) != radius)
                        continue;
                    for (int dy = -3; dy <= 3; dy++)
                    {
                        int x = spawnX + dx;
                        int y = spawnY + dy;
                        if (x < 3 || x >= Main.maxTilesX - 3 || y < 4 || y >= Main.maxTilesY - 4)
                            continue;

                        Vector2 candidate = new Vector2(
                            x * 16f + 8f - NPC.width * 0.5f,
                            y * 16f - NPC.height);
                        if (Collision.SolidCollision(candidate, NPC.width, NPC.height))
                            continue;

                        Tile support = Framing.GetTileSafely(x, y + 1);
                        if (!support.HasTile ||
                            (!Main.tileSolid[support.TileType] && !Main.tileSolidTop[support.TileType]))
                            continue;

                        return candidate;
                    }
                }
            }

            return new Vector2(
                spawnX * 16f + 8f - NPC.width * 0.5f,
                Math.Max(4, spawnY - 4) * 16f);
        }

        public override void AI()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            CapturePlayerAvatarState(_playerAvatar);
            if (_isKnockedOut)
            {
                _playerIntentVelocity = Vector2.Zero;
                _playerJumpRequested = false;
                _playerPhysicalVelocity = Vector2.Zero;
                UpdateKnockoutRecovery();
                SynchronizePlayerVitalsFromCharacter();
                return;
            }

            SyncCharacterVitalsFromNpc();
            if (WorldExplorerManager.IsPaused)
            {
                _playerIntentVelocity = Vector2.Zero;
                _playerJumpRequested = false;
                _playerPhysicalVelocity = Vector2.Zero;
                NPC.velocity = Vector2.Zero;
                return;
            }

            RecordExploration();
            CollectNearbyResourceDrops();
            if (_chestLootTimer > 0)
                _chestLootTimer--;
            if (_chestLootTimer <= 0)
            {
                _chestLootTimer = 12;
                int chestLooted = AgentLootSystem.LootNearbyChests(_character, NPC, 6);
                if (chestLooted > 0)
                {
                    _character.TryAutoEquipBest();
                    _plannerTimer = 0;
                    _navigationRoute.Clear();
                    _chestLootTimer = 3;
                    NPC.netUpdate = true;
                }
            }
            UpdateSurvival();
            ApplyCharacterVitalsToNpc();
            UpdateAutonomousPlan();
            UpdateCraftingBrain();
            UpdateBossCombat();
            _playerJumpRequested = false;
            RunExplorationBrain();

            // The brain chooses the next action. The regular Player.Update loop
            // consumes this intent and owns the actual position/collision physics.
            Vector2 nextIntent = new Vector2(NPC.velocity.X, 0f);
            if (Math.Abs(nextIntent.X - _playerIntentVelocity.X) > 0.05f ||
                _playerJumpRequested != _playerAvatar.controlJump)
                NPC.netUpdate = true;

            _playerIntentVelocity = nextIntent;
            NPC.velocity = Vector2.Zero;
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
                ? (int)((NPC.position.X + NPC.width + 1f) / 16f)
                : (int)((NPC.position.X - 1f) / 16f);
            int topY = (int)(NPC.position.Y / 16f);
            int targetX = frontX;
            int targetY = -1;
            int oreItem = 0;

            // Prefer an ore tile in the explorer's body-height column. Otherwise
            // clear only ordinary dirt/stone; furniture, chests and crafted tiles
            // are never selected for mining.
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

            _mineProgress++;
            NPC.velocity.X = 0f;
            _stuckTimer = 0;

            if (_mineProgress >= _mineRequiredTicks)
            {
                // AI runs only on the server or in single player. KillTile creates
                // the vanilla tile drop; the resulting item is collected by the
                // same persistent inventory system as naturally dropped resources.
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
                NPC.netUpdate = true;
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

            int tileX = Math.Max(0, Math.Min(Main.maxTilesX - 1, (int)(NPC.Center.X / 16f)));
            int tileY = Math.Max(0, Math.Min(Main.maxTilesY - 1, (int)((NPC.position.Y + NPC.height) / 16f)));
            AgentCraftResult result = AgentCraftingSystem.TryCraftDependencyStep(
                _character, _plannedGoalItemType, tileX, tileY);

            if (result.Kind == AgentCraftResultKind.Crafted || result.Kind == AgentCraftResultKind.StationPlaced)
            {
                if (result.Kind == AgentCraftResultKind.Crafted)
                    _character.TryAutoEquipBest();
                _goalPlanSummary = result.Summary;
                _plannerTimer = 0;
                _navigationRoute.Clear();
                NPC.netUpdate = true;
            }
            else if (result.Kind == AgentCraftResultKind.MissingMaterials)
            {
                _goalPlanSummary = result.Summary ?? "Gather materials for a required crafting station.";
                _plannerTimer = 0;
                NPC.netUpdate = true;
            }
            else if (result.Kind == AgentCraftResultKind.NeedsStation &&
                result.StationX >= 0 && result.StationY >= 0)
            {
                _plannedTargetX = result.StationX;
                _plannedTargetY = result.StationY;
                _navigationTargetX = -1;
                _navigationRefreshTimer = 0;
                _goalPlanSummary = result.Summary;
                NPC.netUpdate = true;
            }
        }

        private void UpdateBossCombat()
        {
            if (_bossAttackTimer > 0)
                _bossAttackTimer--;

            int tileX = Math.Max(0, Math.Min(Main.maxTilesX - 1, (int)(NPC.Center.X / 16f)));
            int tileY = Math.Max(0, Math.Min(Main.maxTilesY - 1, (int)((NPC.position.Y + NPC.height) / 16f)));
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
                NPC.netUpdate = true;
            }

            if (_bossAttackTimer > 0 || boss.dontTakeDamage || boss.immortal)
                return;

            int weaponType = _character.GetBestWeaponItemType(preferRanged: true);
            if (weaponType <= ItemID.None || weaponType >= ItemLoader.ItemCount)
                return;

            Item weapon = ContentSamples.ItemsByType[weaponType];
            if (weapon == null || weapon.damage <= 0)
                return;

            Vector2 toBoss = boss.Center - NPC.Center;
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
                    NPC.GetSource_FromAI(), NPC.Center, velocity, projectileType,
                    damage, weapon.knockBack, Main.myPlayer);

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
                    HitDirection = NPC.direction == 0 ? 1 : NPC.direction,
                    Crit = false
                };
                boss.StrikeNPC(hit);
                _bossAttackTimer = cooldown;
            }
        }

        private void UpdateSurvival()
        {
            _character.UpdateSurvivalTimers();
            if (_character.Life < _character.MaxLife * 0.65f)
            {
                if (_character.TryUseBestHealingPotion())
                    NPC.netUpdate = true;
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

            int centerX = Math.Max(2, Math.Min(Main.maxTilesX - 3, (int)(NPC.Center.X / 16f)));
            int bodyY = Math.Max(3, Math.Min(Main.maxTilesY - 3, (int)(NPC.position.Y / 16f)));
            if (HasNearbyTorch(centerX, bodyY, 8))
                return false;

            int feetY = Math.Max(3, Math.Min(Main.maxTilesY - 3, (int)((NPC.position.Y + NPC.height) / 16f)));
            int direction = NPC.direction == 0 ? 1 : NPC.direction;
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
                NPC.netUpdate = true;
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

                float verticalDistance = Math.Abs(item.Center.Y - NPC.Center.Y);
                if (verticalDistance > ResourceSearchVerticalRange)
                    continue;

                float distanceSquared = Vector2.DistanceSquared(item.Center, NPC.Center);
                if (distanceSquared >= bestDistanceSquared)
                    continue;

                bestDistanceSquared = distanceSquared;
                direction = item.Center.X >= NPC.Center.X ? 1 : -1;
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

        public string GetStoredResourceSummary()
        {
            return _character.GetInventorySummary();
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            _character.WriteNetState(writer);
            writer.Write(_tilesMined);
            writer.Write(_oresMined);
            writer.Write(_goalPlanSummary ?? string.Empty);
            writer.Write(_plannedTargetX);
            writer.Write(_plannedTargetY);
            writer.Write((byte)_plannedGoalType);
            writer.Write(_plannedGoalItemType);
            writer.Write(_isKnockedOut);
            writer.Write(_recoveryTimer);
            writer.Write(_playerPhysicalVelocity.X);
            writer.Write(_playerPhysicalVelocity.Y);
            writer.Write(_playerIntentVelocity.X);
            writer.Write(_playerIntentVelocity.Y);
            writer.Write(_playerJumpRequested);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            _character.ReadNetState(reader);
            _tilesMined = Math.Max(0, reader.ReadInt32());
            _oresMined = Math.Max(0, reader.ReadInt32());
            _goalPlanSummary = reader.ReadString();
            _plannedTargetX = reader.ReadInt32();
            _plannedTargetY = reader.ReadInt32();
            _plannedGoalType = (AgentGoalType)reader.ReadByte();
            _plannedGoalItemType = reader.ReadInt32();
            _isKnockedOut = reader.ReadBoolean();
            _recoveryTimer = Math.Max(0, reader.ReadInt32());
            _playerPhysicalVelocity = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            _playerIntentVelocity = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            _playerJumpRequested = reader.ReadBoolean();
            NPC.dontTakeDamage = _isKnockedOut;
            if (_isKnockedOut)
            {
                _character.Life = 0;
                NPC.life = 1;
            }
            else
            {
                _lastKnownNpcLife = NPC.life;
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
            if (_character.RecordVisitedRegion(regionX + regionY * 10000))
                NPC.netUpdate = true;

            // Remember the surface material underfoot and nearby ground.
            for (int offset = -2; offset <= 2; offset += 2)
            {
                int sampleX = Math.Max(0, Math.Min(Main.maxTilesX - 1, tileX + offset));
                Tile tile = Framing.GetTileSafely(sampleX, tileY);
                if (tile.HasTile && _character.RecordKnownTile(tile.TileType))
                    NPC.netUpdate = true;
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
            int currentX = Math.Max(0, Math.Min(Main.maxTilesX - 1, (int)(NPC.Center.X / 16f)));
            int currentY = Math.Max(0, Math.Min(Main.maxTilesY - 1, (int)((NPC.position.Y + NPC.height) / 16f)));
            AgentGoalPlan plan = AgentGoalPlanner.CreatePlan(_character, currentX, currentY, _playerAvatar);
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
                NPC.netUpdate = true;
        }

        private int GetGlobalNavigationDirection(out bool shouldJump)
        {
            shouldJump = false;
            if (_plannedTargetX < 0 || _plannedTargetY < 0)
                return 0;

            if (_navigationRefreshTimer > 0)
                _navigationRefreshTimer--;

            if (_navigationRefreshTimer <= 0 || _navigationRoute.Count == 0 ||
                _navigationTargetX != _plannedTargetX || _navigationTargetY != _plannedTargetY)
            {
                _navigationRoute.Clear();
                _navigationIndex = 0;
                int fromX = Math.Max(0, Math.Min(Main.maxTilesX - 1, (int)(NPC.Center.X / 16f)));
                int fromY = Math.Max(0, Math.Min(Main.maxTilesY - 1, (int)((NPC.position.Y + NPC.height) / 16f)));
                WorldNavigationSystem.TryFindRoute(fromX, fromY, _plannedTargetX, _plannedTargetY, _navigationRoute);
                _navigationIndex = _navigationRoute.Count > 1 ? 1 : 0;
                _navigationRefreshTimer = 300;
                _navigationTargetX = _plannedTargetX;
                _navigationTargetY = _plannedTargetY;
            }

            int currentX = (int)(NPC.Center.X / 16f);
            int currentY = (int)((NPC.position.Y + NPC.height) / 16f);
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
            UpdateResourceTarget();
            UpdateCaveTarget();
            UpdateOreTarget();

            int direction = NPC.ai[1] == 0f
                ? (NPC.direction == 0 ? 1 : NPC.direction)
                : Math.Sign(NPC.ai[1]);
            bool routeJump = false;

            if (_resourceSearchDirection != 0)
            {
                // Loose materials are collected first so ore and block drops do not
                // remain behind after a successful mining run.
                _character.SetGoal(AgentGoalType.GatherResource, _resourceTargetItemType);
                direction = _resourceSearchDirection;
                NPC.ai[0] = 0f;
            }
            else if (_oreTargetDirection != 0)
            {
                _character.SetGoal(AgentGoalType.GatherResource, _oreTargetItemType);
                direction = _oreTargetDirection;
                NPC.ai[0] = 0f;
            }
            else if (!IsUnderground && _caveTargetDirection != 0)
            {
                if (_plannedGoalType == AgentGoalType.ExploreWorld)
                    _character.SetGoal(AgentGoalType.ExploreWorld);
                direction = _caveTargetDirection;
                NPC.ai[0] = 0f;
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
                    int routeDirection = GetGlobalNavigationDirection(out routeJump);
                    if (routeDirection != 0)
                        direction = routeDirection;
                    NPC.ai[0] = 0f;
                }
                else
                {
                    if (_plannedGoalType == AgentGoalType.ExploreWorld)
                        _character.SetGoal(AgentGoalType.ExploreWorld);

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
                    _playerJumpRequested = true;
                    _stuckTimer = 0;
                    NPC.ai[0] = 0f;
                    NPC.netUpdate = true;
                }
            }
            else if (grounded)
            {
                if (routeJump)
                {
                    NPC.velocity.Y = -JumpSpeed;
                    _playerJumpRequested = true;
                }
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
                    _playerJumpRequested = true;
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
            tag["knockedOut"] = _isKnockedOut;
            tag["recoveryTimer"] = _recoveryTimer;
            tag["agentCharacter"] = _character.Save();
            tag["agentName"] = _character.Name ?? NPC.GivenName ?? "Explorer";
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

            string name = tag.ContainsKey("agentName") ? tag.GetString("agentName") : NPC.GivenName;
            _character = new AgentCharacter(string.IsNullOrWhiteSpace(name) ? "Explorer" : name);

            // New saves store the full player-like character. Older prototype
            // saves are migrated into the personal inventory and discovery log.
            if (tag.ContainsKey("agentCharacter"))
            {
                _character.Load(tag.GetCompound("agentCharacter"));
            }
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
                    {
                        if (int.TryParse(value, out int tileType))
                            _character.RecordKnownTile(tileType);
                    }
                }

                if (tag.ContainsKey("visitedRegions"))
                {
                    string saved = tag.GetString("visitedRegions");
                    foreach (string value in saved.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (int.TryParse(value, out int region))
                            _character.RecordVisitedRegion(region);
                    }
                }
            }

            _isKnockedOut = tag.ContainsKey("knockedOut") && tag.GetBool("knockedOut");
            _recoveryTimer = tag.ContainsKey("recoveryTimer") ? Math.Max(0, tag.GetInt("recoveryTimer")) : 0;
            NPC.dontTakeDamage = _isKnockedOut;
            NPC.lifeMax = Math.Max(1, _character.MaxLife);
            if (_isKnockedOut)
            {
                _character.Life = 0;
                NPC.life = 1;
            }
            else
            {
                NPC.life = Math.Max(1, Math.Min(NPC.lifeMax, _character.Life));
            }
            NPC.defense = Math.Max(0, _character.EquippedDefense);
            _lastKnownNpcLife = NPC.life;
            NPC.GivenName = _character.Name;
            NPC.direction = NPC.ai[1] < 0f ? -1 : 1;
            NPC.spriteDirection = NPC.direction;
            _hasLastPosition = false;
            _playerPhysicalVelocity = Vector2.Zero;
            _playerIntentVelocity = Vector2.Zero;
            _playerJumpRequested = false;
            _playerAvatar.Synchronize(_character, NPC, _isKnockedOut);
        }
    }
}
