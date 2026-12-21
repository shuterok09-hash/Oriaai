using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Microsoft.Xna.Framework;
using OriaAI.Content.Systems;
using OriaAI.Content.Knowledge;
using OriaAI.Content.Stages.Stage05_UniversalActions;
using OriaAI.Content.Stages.Stage07_Campaign;
using Terraria;
using Terraria.ID;
using Terraria.ObjectData;
using Terraria.ModLoader;
using Terraria.ModLoader.Default;
using Terraria.ModLoader.IO;

namespace OriaAI.Content.Agents
{
    /// <summary>
    /// Lightweight in-game checks executed by a real dedicated tModLoader server.
    /// These exercise non-combat Player actions and persistence in a generated world.
    /// </summary>
    public sealed class AgentRuntimeTestSystem : ModSystem
    {
        private const int MovementTestTicks = 300;
        private const string WorldAgentsKey = "oriaAIAgentPlayers";

        private static AgentPlayerAvatar _avatar;
        private static Vector2 _startCenter;
        private static int _failures;
        private static bool _running;
        private static bool _startupAttempted;
        private static string _resultFilePath;
        private static string _progressFilePath;

        public override void OnModLoad()
        {
            _resultFilePath = Environment.GetEnvironmentVariable("ORIAAI_GAMETEST_RESULT_FILE");
            _progressFilePath = Environment.GetEnvironmentVariable("ORIAAI_GAMETEST_PROGRESS_FILE");
            WriteProgress("ORIAAI_GAMETEST_MOD_LOADED");
            Console.WriteLine("ORIAAI_GAMETEST_MOD_LOADED");
        }

        public override void OnWorldLoad()
        {
            // Diagnostic marker only: mod world data is loaded after this hook.
            if (Main.netMode == NetmodeID.Server)
                WriteProgress("ORIAAI_GAMETEST_ON_WORLD_LOAD");
        }

        public override void PostWorldLoad()
        {
            // Dedicated-server world load callback, after the agent roster is restored.
            if (Main.netMode == NetmodeID.Server &&
                string.Equals(Environment.GetEnvironmentVariable("ORIAAI_GAMETEST"), "1", StringComparison.Ordinal))
            {
                _startupAttempted = true;
                Console.WriteLine("ORIAAI_GAMETEST_POST_WORLD_LOAD");
                WriteProgress("ORIAAI_GAMETEST_POST_WORLD_LOAD");
                Start();
            }
        }

        public static void StartFromConsole()
        {
            if (Main.netMode != NetmodeID.Server)
            {
                Console.WriteLine("ORIAAI_GAMETEST_FAIL: this command must run on a dedicated server.");
                return;
            }

            // Console commands execute on the server input thread. Queue all
            // world and Player mutations through tModLoader's main-thread dispatcher.
            _ = Main.RunOnMainThread(Start);
        }

        private static void Start()
        {
            _resultFilePath = Environment.GetEnvironmentVariable("ORIAAI_GAMETEST_RESULT_FILE");
            _progressFilePath = Environment.GetEnvironmentVariable("ORIAAI_GAMETEST_PROGRESS_FILE");
            WriteProgress("ORIAAI_GAMETEST_STARTED");
            if (_running)
            {
                Console.WriteLine("ORIAAI_GAMETEST_FAIL: a test run is already active.");
                return;
            }
            _avatar = null;
            _failures = 0;

            try
            {
                int spawnX = Math.Max(10, Math.Min(Main.maxTilesX - 10, Main.spawnTileX));
                int spawnY = Math.Max(10, Math.Min(Main.maxTilesY - 10, Main.spawnTileY));
                Vector2 spawn = new Vector2(spawnX * 16f - 10f, (spawnY - 3) * 16f);

                _avatar = new AgentPlayerAvatar();
                _avatar.InitializeCharacter("OriaAI CI Player", spawn);
                Require(AgentPlayerWorldSystem.RegisterAgent(_avatar), "agent registration");
                Require(_avatar.whoAmI >= 0 && _avatar.whoAmI < Main.player.Length &&
                    ReferenceEquals(Main.player[_avatar.whoAmI], _avatar) && _avatar.active,
                    "native Player slot registration");

                Require(_avatar.Brain.Character.InventoryItemCount > 0, "personal inventory initialization");
                Require(_avatar.Brain.Character.Id.Length > 0, "persistent character identity");

                AgentMultiplayerTests.Run(_avatar, Require);
                AgentEncounterGateTests.Run(_avatar,Require);
                TestPlayerControlMapping();
                TestPlatformDetection();
                TestRopeDetection();
                TestHazardRiskAssessment();
                TestWeightedRouteAvoidsHazard();
                TestMovingProjectileRiskAssessment();
                TestHostileNpcThreatAwareness();
                TestDefensiveStateMachine();
                AgentEncounterRuntimeChecks.Run(_avatar,Require);
                TestDamageInvalidatesRoute();
                TestSafeRespawnSelection();
                TestShallowDropTraversal();
                TestNavigationRetryThrottle();
                TestDoorInteraction();
                TestBuffLifecycle();
                TestBuffPotionConsumption();
                TestInventoryStateCapture();
                TestItemActionRegistry();
                TestSafeLootCategoryFilter();
                TestTileActionRegistry();
                TestVanillaChestTileAction();
                TestVanillaPlacementActions();
                TestVanillaCraftingStationAction();
                TestStage6CraftingAndEquipment();
                TestExtendedPlayerStateRoundTrip();
                TestShallowLedgeMovementSimulation();
                TestMountActivation();
                AgentMemoryRuntimeChecks.Run(Require);
                TestSaveLoadRoundTrip();
                TestWorldSaveCollection();

                _startCenter = _avatar.Center;
                _running = true;
                Console.WriteLine("ORIAAI_GAMETEST_STARTED");

                TestNativePlayerUpdateSimulation();
                // Only advance the registry in an explicitly disposable CI world.
                if (Environment.GetEnvironmentVariable("ORIAAI_GAMETEST") == "1")
                    AgentPlayerSoak.Run(_avatar, Require);
                Finish();
            }
            catch (Exception exception)
            {
                Fail("test setup", exception.Message);
                Finish();
            }
        }

        public override void PostUpdatePlayers()
        {
            // This hook runs as part of the server's real Player update loop,
            // after world data has been loaded and before the next simulation tick.
            if (!_startupAttempted && Main.netMode == NetmodeID.Server &&
                string.Equals(Environment.GetEnvironmentVariable("ORIAAI_GAMETEST"), "1", StringComparison.Ordinal))
            {
                _startupAttempted = true;
                Start();
            }
        }


        private static void TestNativePlayerUpdateSimulation()
        {
            for (int tick = 0; tick < MovementTestTicks; tick++)
            {
                _avatar.Brain.UpdateAI();
                _avatar.Update(_avatar.whoAmI);
                _avatar.Brain.PostPlayerUpdate();
            }

            bool moved = Vector2.Distance(_startCenter, _avatar.Center) > 8f;
            Require(moved, "native Player.Update movement");

            bool slotStillOwned = _avatar.whoAmI >= 0 &&
                _avatar.whoAmI < Main.player.Length &&
                ReferenceEquals(Main.player[_avatar.whoAmI], _avatar) &&
                _avatar.active;
            Require(slotStillOwned, "Player slot remains registered during simulation");
        }

        private static void TestShallowLedgeMovementSimulation()
        {
            Type brainType = typeof(AgentBrain);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            MethodInfo runExploration = brainType.GetMethod("RunExplorationBrain", flags);
            FieldInfo aiField = brainType.GetField("_ai", flags);
            FieldInfo routeField = brainType.GetField("_navigationRoute", flags);
            string[] stateFieldNames =
            {
                "_stuckTimer", "_navigationBlockedAttempts",
                "_resourceSearchTimer", "_resourceSearchDirection", "_resourceTargetItemType",
                "_caveSearchTimer", "_caveTargetDirection",
                "_oreSearchTimer", "_oreTargetDirection", "_oreTargetItemType",
                "_plannedGoalType", "_plannedGoalItemType", "_plannedTargetX", "_plannedTargetY",
                "_navigationIndex", "_navigationRefreshTimer", "_navigationTargetX", "_navigationTargetY",
                "_playerIntentVelocity", "_playerJumpRequested", "_playerDownRequested",
                "_playerUpRequested", "_playerUseItemRequested", "_collideX", "_collideY",
                "_playerPhysicalVelocity", "_hasNetworkPosition", "_lastNetworkPosition"
            };
            var stateFields = new Dictionary<string, FieldInfo>();
            var oldState = new Dictionary<string, object>();
            foreach (string fieldName in stateFieldNames)
            {
                FieldInfo field = brainType.GetField(fieldName, flags);
                if (field == null)
                    throw new MissingFieldException("AgentBrain", fieldName);
                stateFields[fieldName] = field;
            }

            if (runExploration == null || aiField == null || routeField == null)
                throw new MissingMemberException("AgentBrain shallow-ledge movement test members");

            object brain = _avatar.Brain;
            float[] ai = (float[])aiField.GetValue(brain);
            float[] oldAi = (float[])ai.Clone();
            var route = (List<Point>)routeField.GetValue(brain);
            var oldRoute = new List<Point>(route);
            foreach (KeyValuePair<string, FieldInfo> pair in stateFields)
                oldState[pair.Key] = pair.Value.GetValue(brain);

            int originX = Math.Max(20, Math.Min(Main.maxTilesX - 45, Main.spawnTileX + 70));
            int feetY = Math.Max(15, Math.Min(Main.maxTilesY - 20, Main.spawnTileY - 8));
            int leftEdge = originX - 12;
            // The simulation runs 360 native Player ticks; keep the lower runway
            // longer than the full travel distance so the final assertion measures
            // landing, not walking off the far end of the test fixture.
            int rightEdge = Math.Min(Main.maxTilesX - 10, originX + 200);
            var snapshots = new List<TileSnapshot>();
            for (int x = leftEdge - 2; x <= rightEdge + 2; x++)
                for (int y = feetY - 5; y <= feetY + 7; y++)
                    snapshots.Add(CaptureTile(x, y));

            Vector2 originalPosition = _avatar.position;
            Vector2 originalVelocity = _avatar.velocity;
            int originalDirection = _avatar.direction;
            bool originalActive = _avatar.active;
            bool originalDead = _avatar.dead;

            Action<int, int> setSolidTile = (x, y) =>
            {
                Tile tile = Framing.GetTileSafely(x, y);
                tile.HasTile = true;
                tile.TileType = TileID.Dirt;
                tile.TileFrameX = 0;
                tile.TileFrameY = 0;
                tile.Slope = SlopeType.Solid;
                tile.IsHalfBlock = false;
                tile.HasActuator = false;
                tile.IsActuated = false;
                tile.LiquidAmount = 0;
            };

            try
            {
                foreach (TileSnapshot snapshot in snapshots)
                {
                    Tile tile = Framing.GetTileSafely(snapshot.X, snapshot.Y);
                    tile.HasTile = false;
                    tile.LiquidAmount = 0;
                    tile.RedWire = false;
                    tile.BlueWire = false;
                    tile.GreenWire = false;
                    tile.YellowWire = false;
                    tile.HasActuator = false;
                    tile.IsActuated = false;
                    tile.Slope = SlopeType.Solid;
                    tile.IsHalfBlock = false;
                }

                // Build a corridor with a three-tile descent. The lower floor
                // continues far enough that success requires walking past the ledge.
                for (int x = leftEdge; x <= originX; x++)
                    setSolidTile(x, feetY);
                for (int x = originX + 1; x <= rightEdge; x++)
                    setSolidTile(x, feetY + 3);

                _avatar.position = new Vector2(
                    (originX - 8) * 16f + 8f - _avatar.width * 0.5f,
                    feetY * 16f - _avatar.height);
                _avatar.velocity = Vector2.Zero;
                _avatar.direction = 1;
                _avatar.active = true;
                _avatar.dead = false;

                Array.Clear(ai, 0, ai.Length);
                ai[1] = 1f;
                ai[3] = 100000f;
                stateFields["_stuckTimer"].SetValue(brain, 0);
                stateFields["_navigationBlockedAttempts"].SetValue(brain, 0);
                stateFields["_resourceSearchTimer"].SetValue(brain, 100000);
                stateFields["_resourceSearchDirection"].SetValue(brain, 0);
                stateFields["_resourceTargetItemType"].SetValue(brain, ItemID.None);
                stateFields["_caveSearchTimer"].SetValue(brain, 100000);
                stateFields["_caveTargetDirection"].SetValue(brain, 0);
                stateFields["_oreSearchTimer"].SetValue(brain, 100000);
                stateFields["_oreTargetDirection"].SetValue(brain, 0);
                stateFields["_oreTargetItemType"].SetValue(brain, ItemID.None);
                stateFields["_plannedGoalType"].SetValue(brain, AgentGoalType.ExploreWorld);
                stateFields["_plannedGoalItemType"].SetValue(brain, ItemID.None);
                stateFields["_plannedTargetX"].SetValue(brain, -1);
                stateFields["_plannedTargetY"].SetValue(brain, -1);
                stateFields["_navigationIndex"].SetValue(brain, 0);
                stateFields["_navigationRefreshTimer"].SetValue(brain, 0);
                stateFields["_navigationTargetX"].SetValue(brain, -1);
                stateFields["_navigationTargetY"].SetValue(brain, -1);
                stateFields["_playerJumpRequested"].SetValue(brain, false);
                route.Clear();
                WorldNavigationSystem.ClearHazardMemory();

                float startCenterX = _avatar.Center.X;
                int previousDirection = _avatar.direction;
                int directionChanges = 0;
                const int simulationTicks = 360;
                for (int tick = 0; tick < simulationTicks; tick++)
                {
                    stateFields["_playerJumpRequested"].SetValue(brain, false);
                    runExploration.Invoke(brain, null);
                    _avatar.SetAgentControls(
                        _avatar.Brain.PlayerIntentVelocity,
                        _avatar.Brain.PlayerJumpRequested);
                    _avatar.Update(_avatar.whoAmI);
                    _avatar.Brain.PostPlayerUpdate();

                    if (_avatar.direction != previousDirection)
                    {
                        directionChanges++;
                        previousDirection = _avatar.direction;
                    }
                }

                float finalTileX = _avatar.Center.X / 16f;
                int finalFeetY = (int)((_avatar.position.Y + _avatar.height) / 16f);
                float finalVerticalVelocity = _avatar.velocity.Y;
                bool groundedOnLowerPlatform = finalFeetY >= feetY + 2 &&
                    finalFeetY <= feetY + 4 && (bool)stateFields["_collideY"].GetValue(brain);
                Require(finalTileX > originX + 4 && directionChanges <= 1,
                    "native Player movement crosses a three-tile ledge without left/right oscillation");
                Require(groundedOnLowerPlatform && _avatar.Center.X > startCenterX,
                    "native Player lands on the lower platform and keeps making forward progress: " +
                    "finalTileX=" + finalTileX + ", finalFeetY=" + finalFeetY +
                    ", expectedFeetY=" + (feetY + 2) + ".." + (feetY + 4) +
                    ", verticalVelocity=" + finalVerticalVelocity +
                    ", directionChanges=" + directionChanges +
                    ", grounded=" + groundedOnLowerPlatform);
            }
            finally
            {
                foreach (TileSnapshot snapshot in snapshots)
                    RestoreTile(snapshot);

                _avatar.position = originalPosition;
                _avatar.velocity = originalVelocity;
                _avatar.direction = originalDirection;
                _avatar.active = originalActive;
                _avatar.dead = originalDead;
                _avatar.SetAgentControls(Vector2.Zero, false);

                Array.Copy(oldAi, ai, oldAi.Length);
                foreach (KeyValuePair<string, FieldInfo> pair in stateFields)
                    pair.Value.SetValue(brain, oldState[pair.Key]);
                route.Clear();
                route.AddRange(oldRoute);
                WorldNavigationSystem.ClearHazardMemory();
            }
        }


        private static void TestPlayerControlMapping()
        {
            _avatar.SetAgentControls(Vector2.UnitX, true, true, true, true);
            Require(_avatar.controlRight && _avatar.controlJump &&
                _avatar.controlDown && _avatar.controlUp && _avatar.controlUseItem,
                "native Player control mapping");

            _avatar.SetAgentControls(Vector2.Zero, false);
            Require(!_avatar.controlLeft && !_avatar.controlRight &&
                !_avatar.controlJump && !_avatar.controlDown &&
                !_avatar.controlUp && !_avatar.controlUseItem,
                "native Player control reset");
        }

        private static void TestPlatformDetection()
        {
            int x = Math.Max(2, Math.Min(Main.maxTilesX - 3, (int)(_avatar.Center.X / 16f)));
            int y = Math.Max(2, Math.Min(Main.maxTilesY - 3,
                (int)((_avatar.position.Y + _avatar.height + 1f) / 16f)));
            Tile tile = Framing.GetTileSafely(x, y);
            bool originalHasTile = tile.HasTile;
            ushort originalType = tile.TileType;

            try
            {
                tile.HasTile = true;
                tile.TileType = TileID.Platforms;
                bool detected = InvokeBrain<bool>("IsStandingOnPlatform");
                Require(detected, "platform detection");
            }
            finally
            {
                tile.HasTile = originalHasTile;
                if (originalHasTile)
                    tile.TileType = originalType;
            }
        }

        private static void TestRopeDetection()
        {
            int x = Math.Max(2, Math.Min(Main.maxTilesX - 3, (int)(_avatar.Center.X / 16f)));
            int y = Math.Max(2, Math.Min(Main.maxTilesY - 3, (int)(_avatar.position.Y / 16f)));
            Tile tile = Framing.GetTileSafely(x, y);
            bool originalHasTile = tile.HasTile;
            ushort originalType = tile.TileType;
            FieldInfo targetField = typeof(AgentBrain).GetField(
                "_plannedTargetY", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo groundedField = typeof(AgentBrain).GetField(
                "_collideY", BindingFlags.Instance | BindingFlags.NonPublic);
            if (targetField == null || groundedField == null)
                throw new MissingFieldException("AgentBrain rope traversal test fields");

            int originalTarget = (int)targetField.GetValue(_avatar.Brain);
            bool originalGrounded = (bool)groundedField.GetValue(_avatar.Brain);
            try
            {
                tile.HasTile = true;
                tile.TileType = TileID.Rope;
                Require(InvokeBrain<bool>("IsNearRope"), "rope detection");

                // Attached climbers are not grounded; vertical intent must
                // still follow the planned target height.
                int currentY = (int)((_avatar.position.Y + _avatar.height) / 16f);
                groundedField.SetValue(_avatar.Brain, false);
                targetField.SetValue(_avatar.Brain, currentY - 5);
                Require(InvokeBrain<int>("GetRopeTraversalDirection", currentY) == -1,
                    "rope traversal chooses upward direction while airborne");
                targetField.SetValue(_avatar.Brain, currentY + 5);
                Require(InvokeBrain<int>("GetRopeTraversalDirection", currentY) == 1,
                    "rope traversal chooses downward direction while airborne");
                targetField.SetValue(_avatar.Brain, currentY);
                Require(InvokeBrain<int>("GetRopeTraversalDirection", currentY) == 0,
                    "rope traversal stops at target height");
            }
            finally
            {
                tile.HasTile = originalHasTile;
                tile.TileType = originalType;
                targetField.SetValue(_avatar.Brain, originalTarget);
                groundedField.SetValue(_avatar.Brain, originalGrounded);
            }
        }

        private struct TileSnapshot
        {
            public int X;
            public int Y;
            public bool HasTile;
            public ushort TileType;
            public short FrameX;
            public short FrameY;
            public ushort WallType;
            public int WallFrameX;
            public int WallFrameY;
            public SlopeType Slope;
            public bool IsHalfBlock;
            public byte LiquidAmount;
            public int LiquidType;
            public bool RedWire;
            public bool BlueWire;
            public bool GreenWire;
            public bool YellowWire;
            public bool HasActuator;
            public bool IsActuated;
        }

        private static TileSnapshot CaptureTile(int x, int y)
        {
            Tile tile = Framing.GetTileSafely(x, y);
            return new TileSnapshot
            {
                X = x,
                Y = y,
                HasTile = tile.HasTile,
                TileType = tile.TileType,
                FrameX = tile.TileFrameX,
                FrameY = tile.TileFrameY,
                WallType = tile.WallType,
                WallFrameX = tile.WallFrameX,
                WallFrameY = tile.WallFrameY,
                Slope = tile.Slope,
                IsHalfBlock = tile.IsHalfBlock,
                LiquidAmount = tile.LiquidAmount,
                LiquidType = tile.LiquidType,
                RedWire = tile.RedWire,
                BlueWire = tile.BlueWire,
                GreenWire = tile.GreenWire,
                YellowWire = tile.YellowWire,
                HasActuator = tile.HasActuator,
                IsActuated = tile.IsActuated
            };
        }

        private static void RestoreTile(TileSnapshot snapshot)
        {
            Tile tile = Framing.GetTileSafely(snapshot.X, snapshot.Y);
            tile.HasTile = snapshot.HasTile;
            tile.TileType = snapshot.TileType;
            tile.TileFrameX = snapshot.FrameX;
            tile.TileFrameY = snapshot.FrameY;
            tile.WallType = snapshot.WallType;
            tile.WallFrameX = snapshot.WallFrameX;
            tile.WallFrameY = snapshot.WallFrameY;
            tile.Slope = snapshot.Slope;
            tile.IsHalfBlock = snapshot.IsHalfBlock;
            tile.LiquidAmount = snapshot.LiquidAmount;
            tile.LiquidType = snapshot.LiquidType;
            tile.RedWire = snapshot.RedWire;
            tile.BlueWire = snapshot.BlueWire;
            tile.GreenWire = snapshot.GreenWire;
            tile.YellowWire = snapshot.YellowWire;
            tile.HasActuator = snapshot.HasActuator;
            tile.IsActuated = snapshot.IsActuated;
        }

        private static void ClearPlacementTestTile(int x, int y)
        {
            Tile tile = Framing.GetTileSafely(x, y);
            tile.HasTile = false;
            tile.TileType = 0;
            tile.TileFrameX = 0;
            tile.TileFrameY = 0;
            tile.WallType = 0;
            tile.WallFrameX = 0;
            tile.WallFrameY = 0;
            tile.Slope = SlopeType.Solid;
            tile.IsHalfBlock = false;
            tile.LiquidAmount = 0;
            tile.LiquidType = LiquidID.Water;
            tile.RedWire = false;
            tile.BlueWire = false;
            tile.GreenWire = false;
            tile.YellowWire = false;
            tile.HasActuator = false;
            tile.IsActuated = false;
        }


        private static void TestHazardRiskAssessment()
        {
            int centerX = Math.Max(5, Math.Min(Main.maxTilesX - 6, (int)(_avatar.Center.X / 16f) + 10));
            int feetY = Math.Max(5, Math.Min(Main.maxTilesY - 6,
                (int)((_avatar.position.Y + _avatar.height) / 16f)));
            var snapshots = new List<TileSnapshot>();
            bool originalLavaImmune = _avatar.lavaImmune;
            bool originalWaterWalk = _avatar.waterWalk;
            bool originalWaterWalk2 = _avatar.waterWalk2;

            for (int x = centerX - 1; x <= centerX + 1; x++)
                for (int y = feetY - 3; y <= feetY; y++)
                    snapshots.Add(CaptureTile(x, y));

            try
            {
                foreach (TileSnapshot snapshot in snapshots)
                {
                    Tile tile = Framing.GetTileSafely(snapshot.X, snapshot.Y);
                    tile.HasTile = false;
                    tile.LiquidAmount = 0;
                    tile.LiquidType = LiquidID.Water;
                    tile.RedWire = false;
                    tile.BlueWire = false;
                    tile.GreenWire = false;
                    tile.YellowWire = false;
                    tile.HasActuator = false;
                    tile.IsActuated = false;
                }

                _avatar.lavaImmune = false;
                _avatar.waterWalk = false;
                _avatar.waterWalk2 = false;
                int clearRisk = WorldNavigationSystem.GetTraversalRiskPenalty(centerX, feetY, _avatar);
                Require(clearRisk < WorldNavigationSystem.CriticalHazardPenalty,
                    "clear corridor has low navigation risk");

                Tile lava = Framing.GetTileSafely(centerX, feetY - 1);
                lava.LiquidAmount = byte.MaxValue;
                lava.LiquidType = LiquidID.Lava;
                int lavaRisk = WorldNavigationSystem.GetTraversalRiskPenalty(centerX, feetY, _avatar);
                Require(lavaRisk >= WorldNavigationSystem.CriticalHazardPenalty &&
                    !WorldNavigationSystem.IsSafeLandingAt(centerX, feetY, _avatar),
                    "lava is treated as an unsafe route and landing");

                _avatar.lavaImmune = true;
                Require(WorldNavigationSystem.IsSafeLandingAt(centerX, feetY, _avatar),
                    "complete lava immunity changes lava route risk");

                _avatar.lavaImmune = false;
                lava.LiquidAmount = 0;
                Tile spikes = Framing.GetTileSafely(centerX, feetY);
                spikes.HasTile = true;
                spikes.TileType = TileID.Spikes;
                int spikeRisk = WorldNavigationSystem.GetTraversalRiskPenalty(centerX, feetY, _avatar);
                Require(spikeRisk >= WorldNavigationSystem.CriticalHazardPenalty &&
                    !WorldNavigationSystem.IsSafeLandingAt(centerX, feetY, _avatar),
                    "floor spikes are rejected as a landing");

                spikes.HasActuator = true;
                spikes.IsActuated = true;
                int actuatedSpikeRisk = WorldNavigationSystem.GetTraversalRiskPenalty(centerX, feetY, _avatar);
                Require(actuatedSpikeRisk < WorldNavigationSystem.CriticalHazardPenalty,
                    "actuated spikes are treated as disabled hazards");
                spikes.IsActuated = false;
                spikes.HasActuator = false;

                spikes.HasTile = false;
                Tile trap = Framing.GetTileSafely(centerX + 1, feetY - 1);
                trap.HasTile = true;
                trap.TileType = TileID.Traps;
                int trapRisk = WorldNavigationSystem.GetTraversalRiskPenalty(centerX, feetY, _avatar);
                Require(trapRisk >= WorldNavigationSystem.CriticalHazardPenalty,
                    "vanilla trap tiles increase navigation risk");

                trap.RedWire = true;
                int wiredTrapRisk = WorldNavigationSystem.GetTraversalRiskPenalty(centerX, feetY, _avatar);
                Require(wiredTrapRisk >= WorldNavigationSystem.DynamicHazardPenalty,
                    "wired trap tiles receive an additional route penalty");

                trap.HasTile = false;
                trap.RedWire = false;
                long testTick = (long)Main.GameUpdateCount + 10000L;
                WorldNavigationSystem.RecordWireHazardActivation(
                    centerX + 1, feetY - 1, TileID.Traps, testTick);
                int activeWireRisk = WorldNavigationSystem.GetTraversalRiskPenalty(
                    centerX, feetY, _avatar, testTick + 1L);
                int expiredWireRisk = WorldNavigationSystem.GetTraversalRiskPenalty(
                    centerX, feetY, _avatar, testTick + WorldNavigationSystem.RecentWireHazardDuration + 1L);
                Require(activeWireRisk >= WorldNavigationSystem.DynamicHazardPenalty &&
                    expiredWireRisk < WorldNavigationSystem.CriticalHazardPenalty,
                    "recent wire activation creates a temporary dynamic hazard");

                WorldNavigationSystem.ClearHazardMemory();
                trap.HasTile = true;
                trap.TileType = TileID.Traps;
                trap.RedWire = false;
                ModContent.GetInstance<WorldHazardGlobalTile>().HitWire(
                    centerX + 1, feetY - 1, TileID.Traps);
                int observedWireRisk = WorldNavigationSystem.GetTraversalRiskPenalty(
                    centerX, feetY, _avatar);
                Require(observedWireRisk >= WorldNavigationSystem.DynamicHazardPenalty,
                    "GlobalTile HitWire callback records a live trap activation");
                WorldNavigationSystem.ClearHazardMemory();
                trap.HasTile = false;
                trap.RedWire = false;

                WorldNavigationSystem.RecordDamageHazard(centerX, feetY, testTick);
                int damageMemoryRisk = WorldNavigationSystem.GetTraversalRiskPenalty(
                    centerX, feetY, _avatar, testTick + 1L);
                int expiredDamageRisk = WorldNavigationSystem.GetTraversalRiskPenalty(
                    centerX, feetY, _avatar, testTick + WorldNavigationSystem.RecentDamageDuration + 1L);
                Require(damageMemoryRisk >= WorldNavigationSystem.RecentDamagePenalty &&
                    expiredDamageRisk < WorldNavigationSystem.CriticalHazardPenalty,
                    "damage location is remembered temporarily and then expires");

                long blockageTick = testTick + WorldNavigationSystem.RecentDamageDuration + 10L;
                WorldNavigationSystem.RecordNavigationFailure(centerX, feetY, blockageTick);
                int blockedRouteRisk = WorldNavigationSystem.GetTraversalRiskPenalty(
                    centerX, feetY, _avatar, blockageTick + 1L);
                int expiredBlockedRisk = WorldNavigationSystem.GetTraversalRiskPenalty(
                    centerX, feetY, _avatar, blockageTick + WorldNavigationSystem.RecentNavigationFailureDuration + 1L);
                Require(blockedRouteRisk >= WorldNavigationSystem.NavigationFailurePenalty &&
                    expiredBlockedRisk < WorldNavigationSystem.CriticalHazardPenalty,
                    "stuck location is temporarily discouraged by route planning");

                Tile honey = Framing.GetTileSafely(centerX, feetY - 1);
                honey.LiquidAmount = byte.MaxValue;
                honey.LiquidType = LiquidID.Honey;
                int honeyRisk = WorldNavigationSystem.GetTraversalRiskPenalty(centerX, feetY, _avatar);
                Require(honeyRisk > clearRisk && honeyRisk < WorldNavigationSystem.CriticalHazardPenalty,
                    "deep honey adds a soft movement cost");

                honey.LiquidAmount = 0;
                honey.LiquidType = LiquidID.Water;
                honey.LiquidAmount = byte.MaxValue;
                int deepWaterRisk = WorldNavigationSystem.GetTraversalRiskPenalty(centerX, feetY, _avatar);
                Require(deepWaterRisk > clearRisk && deepWaterRisk < WorldNavigationSystem.CriticalHazardPenalty,
                    "deep water remains traversable with a soft cost");

                _avatar.waterWalk = true;
                int waterWalkingRisk = WorldNavigationSystem.GetTraversalRiskPenalty(centerX, feetY, _avatar);
                Require(waterWalkingRisk < deepWaterRisk,
                    "water-walking ability reduces deep-water traversal cost");
                _avatar.waterWalk = false;

                honey.LiquidType = LiquidID.Shimmer;
                int shimmerRisk = WorldNavigationSystem.GetTraversalRiskPenalty(centerX, feetY, _avatar);
                Require(shimmerRisk >= WorldNavigationSystem.CriticalHazardPenalty &&
                    !WorldNavigationSystem.IsSafeLandingAt(centerX, feetY, _avatar),
                    "shimmer is rejected as a safe landing liquid");
            }
            finally
            {
                _avatar.lavaImmune = originalLavaImmune;
                _avatar.waterWalk = originalWaterWalk;
                _avatar.waterWalk2 = originalWaterWalk2;
                foreach (TileSnapshot snapshot in snapshots)
                    RestoreTile(snapshot);
                WorldNavigationSystem.ClearHazardMemory();
            }
        }

        private static void TestWeightedRouteAvoidsHazard()
        {
            int fromX = Math.Max(12, Math.Min(Main.maxTilesX - 80,
                (int)(_avatar.Center.X / 16f) + 20));
            int fromY = Math.Max(15, Math.Min(Main.maxTilesY - 20,
                (int)((_avatar.position.Y + _avatar.height) / 16f)));
            int targetX = Math.Min(Main.maxTilesX - 8, fromX + 40);
            int baseCellX = (fromX / WorldNavigationSystem.CellSize) *
                WorldNavigationSystem.CellSize + WorldNavigationSystem.CellSize / 2;
            int baseCellY = (fromY / WorldNavigationSystem.CellSize) *
                WorldNavigationSystem.CellSize + WorldNavigationSystem.CellSize / 2;
            int barrierX = baseCellX + WorldNavigationSystem.CellSize * 4;
            int minX = Math.Max(3, baseCellX - 8);
            int maxX = Math.Min(Main.maxTilesX - 4, targetX + 8);
            int minY = Math.Max(4, baseCellY - 12);
            int maxY = Math.Min(Main.maxTilesY - 4, baseCellY + 12);
            var snapshots = new List<TileSnapshot>();

            for (int x = minX; x <= maxX; x++)
                for (int y = minY; y <= maxY; y++)
                    snapshots.Add(CaptureTile(x, y));

            try
            {
                foreach (TileSnapshot snapshot in snapshots)
                {
                    Tile tile = Framing.GetTileSafely(snapshot.X, snapshot.Y);
                    tile.HasTile = false;
                    tile.LiquidAmount = 0;
                    tile.LiquidType = LiquidID.Water;
                    tile.RedWire = false;
                    tile.BlueWire = false;
                    tile.GreenWire = false;
                    tile.YellowWire = false;
                    tile.HasActuator = false;
                    tile.IsActuated = false;
                }

                Tile barrier = Framing.GetTileSafely(barrierX, baseCellY - 1);
                barrier.LiquidAmount = byte.MaxValue;
                barrier.LiquidType = LiquidID.Lava;
                WorldNavigationSystem.ClearHazardMemory();

                var route = new List<Point>();
                bool found = WorldNavigationSystem.TryFindRoute(
                    fromX, fromY, targetX, fromY, route, _avatar);
                bool hasDetour = false;
                bool avoidsCriticalCells = found && route.Count > 0;
                foreach (Point waypoint in route)
                {
                    if (Math.Abs(waypoint.Y - route[0].Y) >= WorldNavigationSystem.CellSize)
                        hasDetour = true;
                    if (WorldNavigationSystem.GetTraversalRiskPenalty(
                        waypoint.X, waypoint.Y, _avatar) >= WorldNavigationSystem.CriticalHazardPenalty)
                        avoidsCriticalCells = false;
                }

                Require(found, "weighted A star finds a route around a lava patch");
                Require(hasDetour && avoidsCriticalCells,
                    "weighted A star selects a longer safe corridor instead of the lava cell");
            }
            finally
            {
                foreach (TileSnapshot snapshot in snapshots)
                    RestoreTile(snapshot);
                WorldNavigationSystem.ClearHazardMemory();
            }
        }

        private static void TestMovingProjectileRiskAssessment()
        {
            if (Main.projectile == null || Main.projectile.Length == 0)
            {
                Require(false, "hostile projectile array is available");
                return;
            }

            int projectileIndex = Array.FindIndex(
                Main.projectile, candidate => candidate != null && !candidate.active);
            if (projectileIndex < 0)
            {
                Require(false, "an inactive projectile slot is available for the hazard test");
                return;
            }

            Projectile projectile = Main.projectile[projectileIndex];
            bool originalActive = projectile.active;
            bool originalHostile = projectile.hostile;
            bool originalFriendly = projectile.friendly;
            int originalDamage = projectile.damage;
            int originalWidth = projectile.width;
            int originalHeight = projectile.height;
            Vector2 originalPosition = projectile.position;
            Vector2 originalVelocity = projectile.velocity;

            try
            {
                int centerX = Math.Max(8, Math.Min(Main.maxTilesX - 10,
                    (int)(_avatar.Center.X / 16f) + 10));
                int feetY = Math.Max(5, Math.Min(Main.maxTilesY - 6,
                    (int)((_avatar.position.Y + _avatar.height) / 16f)));

                // Start outside the sampled body area and cross it within the
                // prediction horizon. A current-position-only check must not pass.
                projectile.active = true;
                projectile.hostile = true;
                projectile.friendly = false;
                projectile.damage = 15;
                projectile.width = 8;
                projectile.height = 8;
                projectile.position = new Vector2(
                    centerX * 16f + 8f - 4f - 72f,
                    feetY * 16f - 34f);
                projectile.velocity = new Vector2(8f, 0f);

                WorldNavigationSystem.ClearHazardMemory();
                int risk = WorldNavigationSystem.GetTraversalRiskPenalty(
                    centerX, feetY, _avatar);
                Require(risk >= WorldNavigationSystem.DynamicHazardPenalty,
                    "short-horizon hostile projectile path is treated as a navigation hazard");
            }
            finally
            {
                projectile.active = originalActive;
                projectile.hostile = originalHostile;
                projectile.friendly = originalFriendly;
                projectile.damage = originalDamage;
                projectile.width = originalWidth;
                projectile.height = originalHeight;
                projectile.position = originalPosition;
                projectile.velocity = originalVelocity;
                WorldNavigationSystem.ClearHazardMemory();
            }
        }

        private static void TestHostileNpcThreatAwareness()
        {
            if (Main.npc == null || Main.npc.Length == 0)
            {
                Require(false, "NPC array is available for hostile-awareness validation");
                return;
            }

            int npcIndex = Array.FindIndex(
                Main.npc, candidate => candidate != null && !candidate.active);
            if (npcIndex < 0)
            {
                Require(false, "an inactive NPC slot is available for hostile-awareness validation");
                return;
            }

            NPC npc = Main.npc[npcIndex];
            bool originalActive = npc.active;
            bool originalFriendly = npc.friendly;
            bool originalTownNpc = npc.townNPC;
            int originalDamage = npc.damage;
            int originalLife = npc.life;
            int originalWidth = npc.width;
            int originalHeight = npc.height;
            bool originalNoGravity = npc.noGravity;
            Vector2 originalPosition = npc.position;
            Vector2 originalVelocity = npc.velocity;

            try
            {
                int centerX = Math.Max(10, Math.Min(Main.maxTilesX - 12,
                    (int)(_avatar.Center.X / 16f) + 10));
                int feetY = Math.Max(6, Math.Min(Main.maxTilesY - 8,
                    (int)((_avatar.position.Y + _avatar.height) / 16f)));

                npc.active = true;
                npc.friendly = false;
                npc.townNPC = false;
                npc.damage = 24;
                npc.life = 100;
                npc.width = 20;
                npc.height = 40;
                npc.noGravity = false;
                npc.position = new Vector2(centerX * 16f + 4f, feetY * 16f - 28f);
                npc.velocity = Vector2.Zero;

                Require(WorldNavigationSystem.IsHostileNpcThreat(npc),
                    "ordinary hostile NPCs are recognized as defensive navigation threats");
                WorldNavigationSystem.ClearHazardMemory();
                int groundThreat = WorldNavigationSystem.GetHostileNpcThreatPenalty(
                    centerX, feetY, _avatar);
                int combinedGroundRisk = WorldNavigationSystem.GetTraversalRiskPenalty(
                    centerX, feetY, _avatar);
                Require(groundThreat >= WorldNavigationSystem.HostileNpcThreatPenalty &&
                    combinedGroundRisk >= WorldNavigationSystem.HostileNpcThreatPenalty,
                    "ordinary ground NPCs contribute to the shared navigation threat field");

                // A no-gravity NPC crossing the player's vertical lane must be
                // forecast even while it is still outside the player's current body box.
                npc.noGravity = true;
                npc.position = new Vector2((centerX - 6) * 16f, (feetY - 5) * 16f);
                npc.velocity = new Vector2(8f, 0f);
                WorldNavigationSystem.ClearHazardMemory();
                int flyingThreat = WorldNavigationSystem.GetHostileNpcThreatPenalty(
                    centerX, feetY, _avatar);
                Require(flyingThreat >= WorldNavigationSystem.HostileNpcThreatPenalty,
                    "short-horizon prediction recognizes a flying NPC crossing the player's lane");

                npc.friendly = true;
                Require(!WorldNavigationSystem.IsHostileNpcThreat(npc),
                    "friendly NPCs are excluded from hostile threat detection");
                npc.friendly = false;
                npc.damage = 0;
                Require(!WorldNavigationSystem.IsHostileNpcThreat(npc),
                    "non-damaging NPCs are excluded from hostile threat detection");

                Require(WorldNavigationSystem.SelectHostileNpcEvadeDirection(
                        1, 0, WorldNavigationSystem.HostileNpcThreatPenalty, 0, 0, 0) == -1,
                    "defensive navigation turns away from a hostile NPC directly ahead");
                Require(WorldNavigationSystem.SelectHostileNpcEvadeDirection(
                        1, WorldNavigationSystem.HostileNpcThreatPenalty,
                        WorldNavigationSystem.HostileNpcThreatPenalty, 0, 0,
                        WorldNavigationSystem.HostileNpcThreatPenalty) == -1,
                    "defensive navigation escapes toward the safer side when already near a hostile NPC");
                Require(WorldNavigationSystem.SelectHostileNpcEvadeDirection(
                        1, WorldNavigationSystem.HostileNpcThreatPenalty,
                        WorldNavigationSystem.HostileNpcThreatPenalty,
                        WorldNavigationSystem.HostileNpcThreatPenalty,
                        WorldNavigationSystem.HostileNpcThreatPenalty,
                        WorldNavigationSystem.HostileNpcThreatPenalty) == 1,
                    "equal-threat lanes preserve heading instead of oscillating left and right");
                Require(WorldNavigationSystem.ShouldSuppressJumpTowardHostileNpc(
                        0, WorldNavigationSystem.HostileNpcThreatPenalty),
                    "navigation suppresses jumps toward a hostile NPC occupying the forward lane");
                Require(!WorldNavigationSystem.ShouldSuppressJumpTowardHostileNpc(0, 0),
                    "ordinary traversal keeps its jump policy when no NPC threat is nearby");

                Require(WorldNavigationSystem.ShouldEnterDefensiveRetreat(
                        30, 100, 0, WorldNavigationSystem.HostileNpcThreatPenalty, 0),
                    "low-health agent prioritizes retreat when a hostile is in a nearby lane");
                Require(!WorldNavigationSystem.ShouldEnterDefensiveRetreat(
                        45, 100, 0, WorldNavigationSystem.HostileNpcThreatPenalty, 0),
                    "healthy agent does not abandon exploration for a nearby hostile");
                Require(!WorldNavigationSystem.ShouldEnterDefensiveRetreat(
                        30, 100, 0, 0, 0),
                    "low-health agent does not retreat when no hostile threat is nearby");
                Require(WorldNavigationSystem.SelectDefensiveRetreatDirection(
                        1, WorldNavigationSystem.HostileNpcThreatPenalty, 0) == -1,
                    "low-health retreat reverses into a clear lane");
                Require(WorldNavigationSystem.SelectDefensiveRetreatDirection(
                        1, WorldNavigationSystem.HostileNpcThreatPenalty,
                        WorldNavigationSystem.HostileNpcThreatPenalty) == 0,
                    "low-health retreat holds when both lanes are threatened");
                Require(WorldNavigationSystem.SelectDefensiveRetreatDirection(
                        -1, 0, WorldNavigationSystem.HostileNpcThreatPenalty) == -1,
                    "low-health retreat keeps moving forward when the threat is behind");
            }
            finally
            {
                npc.active = originalActive;
                npc.friendly = originalFriendly;
                npc.townNPC = originalTownNpc;
                npc.damage = originalDamage;
                npc.life = originalLife;
                npc.width = originalWidth;
                npc.height = originalHeight;
                npc.noGravity = originalNoGravity;
                npc.position = originalPosition;
                npc.velocity = originalVelocity;
                WorldNavigationSystem.ClearHazardMemory();
            }
        }

        private static void TestDefensiveStateMachine()
        {
            var machine = new AgentDefensiveStateMachine();

            AgentDefensiveDecision calm = machine.Update(
                1, 100, 100, false, 1, true, true);
            Require(calm.State == AgentDefensiveState.Exploring &&
                !calm.IsDefending && !calm.SuppressJump,
                "defensive state machine leaves ordinary exploration unchanged");

            AgentDefensiveDecision detected = machine.Update(
                1, 100, 100, true, -1, true, true);
            Require(detected.State == AgentDefensiveState.ThreatDetected &&
                detected.EnteredDefensiveState && detected.Direction == -1,
                "defensive state machine registers a new threat and selects the safer lane");

            AgentDefensiveDecision evading = machine.Update(
                1, 100, 100, true, -1, true, true);
            Require(evading.State == AgentDefensiveState.Evading &&
                evading.SuppressJump && evading.SuspendTraversalActions,
                "defensive state machine transitions from detection into evasion");

            AgentDefensiveDecision retreating = machine.Update(
                1, 30, 100, true, -1, true, false);
            Require(retreating.State == AgentDefensiveState.Retreating &&
                retreating.Direction == -1,
                "defensive state machine prioritizes retreat at critical health");

            AgentDefensiveDecision holding = machine.Update(
                1, 30, 100, true, -1, false, false);
            Require(holding.State == AgentDefensiveState.Holding &&
                holding.HoldPosition,
                "defensive state machine holds when both escape lanes are unsafe");

            AgentDefensiveDecision recovering = machine.Update(
                1, 100, 100, false, 1, true, true);
            Require(recovering.State == AgentDefensiveState.Recovering &&
                recovering.IsDefending,
                "defensive state machine enters recovery after a threat clears");

            int recoveryTicks = 0;
            while (machine.IsDefending &&
                recoveryTicks < AgentDefensiveStateMachine.RetreatDurationTicks + 2)
            {
                machine.Update(1, 100, 100, false, 1, true, true);
                recoveryTicks++;
            }
            Require(machine.State == AgentDefensiveState.Exploring,
                "defensive state machine eventually resumes exploration after recovery");

            AgentDefensiveDecision verticalClimb = machine.Update(
                1, 100, 100, true, 1, false, false, -1);
            Require(verticalClimb.State == AgentDefensiveState.ThreatDetected &&
                verticalClimb.VerticalDirection == -1 &&
                verticalClimb.IsDefending && !verticalClimb.HoldPosition,
                "defensive state machine selects a verified upward route when both horizontal lanes are blocked");

            AgentDefensiveDecision verticalRetreat = machine.Update(
                1, 25, 100, true, 1, false, false, 1);
            Require(verticalRetreat.State == AgentDefensiveState.Retreating &&
                verticalRetreat.VerticalDirection == 1 &&
                !verticalRetreat.HoldPosition,
                "low-health defensive state machine accepts a checked downward escape route");

            AgentDefensiveDecision blocked = machine.Update(
                1, 100, 100, true, 1, false, false);
            Require(blocked.State == AgentDefensiveState.Holding &&
                blocked.HoldPosition && blocked.SuppressJump,
                "defensive state machine blocks movement when no horizontal or vertical safe lane exists");
        }


        private static void TestDamageInvalidatesRoute()
        {
            Type brainType = typeof(AgentBrain);
            FieldInfo routeField = brainType.GetField(
                "_navigationRoute", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo indexField = brainType.GetField(
                "_navigationIndex", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo refreshField = brainType.GetField(
                "_navigationRefreshTimer", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo navigationXField = brainType.GetField(
                "_navigationTargetX", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo navigationYField = brainType.GetField(
                "_navigationTargetY", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo recoveryField = brainType.GetField(
                "_damageRecoveryTimer", BindingFlags.Instance | BindingFlags.NonPublic);
            MethodInfo registerDamage = brainType.GetMethod(
                "RegisterDamageHazard", BindingFlags.Instance | BindingFlags.NonPublic);

            if (routeField == null || indexField == null || refreshField == null ||
                navigationXField == null || navigationYField == null ||
                recoveryField == null || registerDamage == null)
                throw new MissingMemberException("AgentBrain damage recovery test members");

            object brain = _avatar.Brain;
            var route = (List<Point>)routeField.GetValue(brain);
            Point[] oldRoute = route.ToArray();
            int oldIndex = (int)indexField.GetValue(brain);
            int oldRefresh = (int)refreshField.GetValue(brain);
            int oldNavigationX = (int)navigationXField.GetValue(brain);
            int oldNavigationY = (int)navigationYField.GetValue(brain);
            int oldRecovery = (int)recoveryField.GetValue(brain);

            try
            {
                route.Clear();
                route.Add(new Point(123, 456));
                indexField.SetValue(brain, 0);
                refreshField.SetValue(brain, 100);
                navigationXField.SetValue(brain, 20);
                navigationYField.SetValue(brain, 30);
                WorldNavigationSystem.ClearHazardMemory();

                registerDamage.Invoke(brain, null);

                int centerX = (int)(_avatar.Center.X / 16f);
                int feetY = (int)((_avatar.position.Y + _avatar.height) / 16f);
                int damageRisk = WorldNavigationSystem.GetTraversalRiskPenalty(
                    centerX, feetY, _avatar);
                Require(route.Count == 0 &&
                    (int)refreshField.GetValue(brain) == 0 &&
                    (int)navigationXField.GetValue(brain) == -1 &&
                    (int)navigationYField.GetValue(brain) == -1 &&
                    (int)recoveryField.GetValue(brain) == 90 &&
                    damageRisk >= WorldNavigationSystem.RecentDamagePenalty,
                    "damage memory invalidates the current route and starts recovery");
            }
            finally
            {
                route.Clear();
                route.AddRange(oldRoute);
                indexField.SetValue(brain, oldIndex);
                refreshField.SetValue(brain, oldRefresh);
                navigationXField.SetValue(brain, oldNavigationX);
                navigationYField.SetValue(brain, oldNavigationY);
                recoveryField.SetValue(brain, oldRecovery);
                WorldNavigationSystem.ClearHazardMemory();
            }
        }

        private static void TestSafeRespawnSelection()
        {
            Vector2 respawn = InvokeBrain<Vector2>("FindSafeRespawnPosition");
            int tileX = (int)((respawn.X + _avatar.width * 0.5f) / 16f);
            int feetY = (int)((respawn.Y + _avatar.height) / 16f);
            bool insideWorld = tileX >= 3 && tileX < Main.maxTilesX - 3 &&
                feetY >= 4 && feetY < Main.maxTilesY - 4;
            bool clearBody = insideWorld &&
                !Collision.SolidCollision(respawn, _avatar.width, _avatar.height);
            bool safeRisk = insideWorld &&
                WorldNavigationSystem.IsSafeLandingAt(tileX, feetY, _avatar);
            Tile support = insideWorld ? Framing.GetTileSafely(tileX, feetY) : Framing.GetTileSafely(0, 0);
            bool stableSupport = support.HasUnactuatedTile &&
                (Main.tileSolid[support.TileType] || Main.tileSolidTop[support.TileType]);

            Require(clearBody && safeRisk,
                "respawn search avoids solid and critical-hazard cells");
            Require(stableSupport,
                "respawn search chooses an active solid landing support");
        }

        private static void TestShallowDropTraversal()
        {
            MethodInfo safeDropMethod = typeof(AgentBrain).GetMethod(
                "HasSafeDropAhead", BindingFlags.Instance | BindingFlags.NonPublic);
            if (safeDropMethod == null)
                throw new MissingMethodException(typeof(AgentBrain).FullName, "HasSafeDropAhead");

            int originX = Math.Max(10, Math.Min(Main.maxTilesX - 10, Main.spawnTileX + 40));
            int feetY = Math.Max(10, Math.Min(Main.maxTilesY - 25, Main.spawnTileY));
            int targetX = originX + 1;
            var snapshots = new List<TileSnapshot>();
            for (int x = originX - 3; x <= originX + 3; x++)
                for (int y = feetY - 4; y <= feetY + 21; y++)
                    snapshots.Add(CaptureTile(x, y));

            Vector2 originalPosition = _avatar.position;
            Vector2 originalVelocity = _avatar.velocity;
            int originalDirection = _avatar.direction;

            Action<int, int> setSolidTile = (x, y) =>
            {
                Tile tile = Framing.GetTileSafely(x, y);
                tile.HasTile = true;
                tile.TileType = TileID.Dirt;
                tile.TileFrameX = 0;
                tile.TileFrameY = 0;
                tile.Slope = SlopeType.Solid;
                tile.IsHalfBlock = false;
                tile.HasActuator = false;
                tile.IsActuated = false;
                tile.LiquidAmount = 0;
            };

            try
            {
                foreach (TileSnapshot snapshot in snapshots)
                {
                    Tile tile = Framing.GetTileSafely(snapshot.X, snapshot.Y);
                    tile.HasTile = false;
                    tile.LiquidAmount = 0;
                    tile.RedWire = false;
                    tile.BlueWire = false;
                    tile.GreenWire = false;
                    tile.YellowWire = false;
                    tile.HasActuator = false;
                    tile.IsActuated = false;
                    tile.Slope = SlopeType.Solid;
                    tile.IsHalfBlock = false;
                }

                // Keep one supporting block directly behind the edge. The
                // descent check must not mistake that trailing support for a wall.
                for (int x = originX - 2; x <= originX; x++)
                    setSolidTile(x, feetY);

                _avatar.position = new Vector2(
                    originX * 16f + 8f - _avatar.width * 0.5f,
                    feetY * 16f - _avatar.height);
                _avatar.velocity = Vector2.Zero;
                _avatar.direction = 1;
                WorldNavigationSystem.ClearHazardMemory();

                for (int drop = 1; drop <= 3; drop++)
                {
                    setSolidTile(targetX, feetY + drop);
                    bool accepted = (bool)safeDropMethod.Invoke(_avatar.Brain, new object[] { 1 });
                    Require(accepted,
                        "local navigation accepts a safe " + drop +
                        "-tile descent instead of reversing at a shallow ledge");
                    Framing.GetTileSafely(targetX, feetY + drop).HasTile = false;
                }

                // An obstruction in the landing corridor must still reject the drop.
                setSolidTile(targetX + 1, feetY + 1);
                setSolidTile(targetX, feetY + 3);
                bool blockedAccepted = (bool)safeDropMethod.Invoke(_avatar.Brain, new object[] { 1 });
                Require(!blockedAccepted,
                    "local navigation rejects a shallow descent with a blocked landing corridor");

                Framing.GetTileSafely(targetX + 1, feetY + 1).HasTile = false;
                Framing.GetTileSafely(targetX, feetY + 3).HasTile = false;

                // A landing beyond the configured maximum depth remains disallowed.
                setSolidTile(targetX, feetY + 19);
                bool deepDropAccepted = (bool)safeDropMethod.Invoke(_avatar.Brain, new object[] { 1 });
                Require(!deepDropAccepted,
                    "local navigation keeps the maximum safe-drop depth limit");
            }
            finally
            {
                foreach (TileSnapshot snapshot in snapshots)
                    RestoreTile(snapshot);
                _avatar.position = originalPosition;
                _avatar.velocity = originalVelocity;
                _avatar.direction = originalDirection;
                WorldNavigationSystem.ClearHazardMemory();
            }
        }


        private static void TestNavigationRetryThrottle()
        {
            Type brainType = typeof(AgentBrain);
            FieldInfo refreshField = brainType.GetField(
                "_navigationRefreshTimer", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo targetXField = brainType.GetField(
                "_plannedTargetX", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo targetYField = brainType.GetField(
                "_plannedTargetY", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo navigationXField = brainType.GetField(
                "_navigationTargetX", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo navigationYField = brainType.GetField(
                "_navigationTargetY", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo routeIndexField = brainType.GetField(
                "_navigationIndex", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo routeField = brainType.GetField(
                "_navigationRoute", BindingFlags.Instance | BindingFlags.NonPublic);
            MethodInfo directionMethod = brainType.GetMethod(
                "GetGlobalNavigationDirection", BindingFlags.Instance | BindingFlags.NonPublic);

            if (refreshField == null || targetXField == null || targetYField == null ||
                navigationXField == null || navigationYField == null ||
                routeIndexField == null || routeField == null || directionMethod == null)
                throw new MissingMemberException("AgentBrain navigation retry test members");

            object brain = _avatar.Brain;
            int oldRefresh = (int)refreshField.GetValue(brain);
            int oldTargetX = (int)targetXField.GetValue(brain);
            int oldTargetY = (int)targetYField.GetValue(brain);
            int oldNavigationX = (int)navigationXField.GetValue(brain);
            int oldNavigationY = (int)navigationYField.GetValue(brain);
            int oldRouteIndex = (int)routeIndexField.GetValue(brain);
            var route = (List<Point>)routeField.GetValue(brain);
            Point[] oldRoute = route.ToArray();

            try
            {
                int currentX = (int)(_avatar.Center.X / 16f);
                int currentY = (int)((_avatar.position.Y + _avatar.height) / 16f);
                int targetX = Math.Min(Main.maxTilesX - 2, currentX + 40);
                int targetY = currentY;

                targetXField.SetValue(brain, targetX);
                targetYField.SetValue(brain, targetY);
                navigationXField.SetValue(brain, targetX);
                navigationYField.SetValue(brain, targetY);
                refreshField.SetValue(brain, 10);
                routeIndexField.SetValue(brain, 0);
                route.Clear();

                int expandedBefore = WorldNavigationSystem.LastExpandedNodeCount;
                directionMethod.Invoke(brain, new object[] { false, false });
                int refreshAfter = (int)refreshField.GetValue(brain);
                Require(refreshAfter == 9 &&
                    WorldNavigationSystem.LastExpandedNodeCount == expandedBefore,
                    "empty route waits for retry cooldown instead of rerunning A star");
            }
            finally
            {
                refreshField.SetValue(brain, oldRefresh);
                targetXField.SetValue(brain, oldTargetX);
                targetYField.SetValue(brain, oldTargetY);
                navigationXField.SetValue(brain, oldNavigationX);
                navigationYField.SetValue(brain, oldNavigationY);
                routeIndexField.SetValue(brain, oldRouteIndex);
                route.Clear();
                route.AddRange(oldRoute);
            }
        }

        private static void TestDoorInteraction()
        {
            int doorX = Math.Max(10, Math.Min(Main.maxTilesX - 10, Main.maxTilesX / 2));
            int doorY = 12;
            var snapshots = new List<TileSnapshot>();
            Vector2 oldPosition = _avatar.position;

            try
            {
                // Vanilla PlaceDoor expects solid anchor tiles above and below
                // the 3-tile door: j-2 and j+2. Here the door spans doorY..doorY+2.
                for (int y = doorY - 1; y <= doorY + 2; y++)
                    snapshots.Add(CaptureTile(doorX, y));

                for (int x = doorX - 1; x <= doorX + 1; x++)
                    snapshots.Add(CaptureTile(x, doorY + 3));

                for (int y = doorY; y <= doorY + 2; y++)
                {
                    Tile tile = Framing.GetTileSafely(doorX, y);
                    tile.HasTile = false;
                    tile.LiquidAmount = 0;
                }

                Tile ceiling = Framing.GetTileSafely(doorX, doorY - 1);
                ceiling.HasTile = true;
                ceiling.TileType = TileID.WoodBlock;
                ceiling.LiquidAmount = 0;

                for (int x = doorX - 1; x <= doorX + 1; x++)
                {
                    Tile floor = Framing.GetTileSafely(x, doorY + 3);
                    floor.HasTile = true;
                    floor.TileType = TileID.WoodBlock;
                    floor.LiquidAmount = 0;
                }

                bool placed = WorldGen.PlaceDoor(doorX, doorY + 1, TileID.ClosedDoor);
                Tile placedDoor = Framing.GetTileSafely(doorX, doorY);
                if (!placed || !placedDoor.HasTile || !TileLoader.IsClosedDoor(placedDoor))
                {
                    Require(false, "test door placement");
                    return;
                }

                _avatar.direction = 1;
                _avatar.position = new Vector2((doorX - 20) * 16f, doorY * 16f);
                AgentTileActionResult outOfReach = AgentTileActionSystem.TryExecute(
                    _avatar, doorX, doorY);
                Require(outOfReach.Status == AgentTileActionStatus.Rejected &&
                    TileLoader.IsClosedDoor(Framing.GetTileSafely(doorX, doorY)),
                    "Stage 5 rejects vanilla door interactions outside Terraria reach");

                _avatar.position = new Vector2(doorX * 16f - _avatar.width - 2f, doorY * 16f);
                AgentTileActionResult doorAction = AgentTileActionSystem.TryExecute(
                    _avatar, doorX, doorY);
                Tile after = Framing.GetTileSafely(doorX, doorY);
                Require(doorAction.Succeeded &&
                    doorAction.HandlerId == "oriaai.vanilla.open-door" &&
                    (!after.HasTile || !TileLoader.IsClosedDoor(after)),
                    "Stage 5 opens a vanilla door through the tile-action registry");

                // AgentBrain now plans/chooses the target but no longer mutates the door directly.
                Require(!InvokeBrain<bool>("TryOpenDoor", 1),
                    "Stage 2 does not perform a duplicate door interaction after Stage 5 opens it");
            }
            finally
            {
                _avatar.position = oldPosition;
                foreach (TileSnapshot snapshot in snapshots)
                    RestoreTile(snapshot);
            }
        }

        private static void TestBuffLifecycle()
        {
            _avatar.ClearBuff(BuffID.Swiftness);
            _avatar.AddBuff(BuffID.Swiftness, 120);
            int index = Array.IndexOf(_avatar.buffType, BuffID.Swiftness);
            Require(index >= 0, "buff application");

            if (index < 0)
                return;

            int before = _avatar.buffTime[index];
            InvokeBrain<object>("UpdateAgentBuffTimers");
            index = Array.IndexOf(_avatar.buffType, BuffID.Swiftness);
            Require(index >= 0 && _avatar.buffTime[index] < before, "buff timer progression");

            index = Array.IndexOf(_avatar.buffType, BuffID.Swiftness);
            if (index >= 0)
                _avatar.buffTime[index] = 1;

            InvokeBrain<object>("UpdateAgentBuffTimers");
            Require(Array.IndexOf(_avatar.buffType, BuffID.Swiftness) < 0, "buff expiration clears correct buff ID");
        }

        private static void TestBuffPotionConsumption()
        {
            _avatar.ClearBuff(BuffID.Swiftness);
            _avatar.Brain.Character.TryAddItem(ItemID.SwiftnessPotion, 1);
            _avatar.SynchronizeCharacter(_avatar.Brain.Character);

            InvokeBrain<object>("TryUseBuffPotion");

            Require(_avatar.Brain.Character.CountItem(ItemID.SwiftnessPotion) == 0,
                "personal buff potion is consumed");
            Require(Array.IndexOf(_avatar.buffType, BuffID.Swiftness) >= 0,
                "personal buff potion applies its effect");

            int healingConsumableType = ItemID.None;
            for (int itemType = 1; itemType < ItemLoader.ItemCount; itemType++)
            {
                Item sample = ContentSamples.ItemsByType[itemType];
                if (sample != null && !sample.IsAir &&
                    sample.consumable && sample.healLife > 0)
                {
                    healingConsumableType = itemType;
                    break;
                }
            }

            Require(healingConsumableType > ItemID.None,
                "Stage 5 finds a vanilla healing consumable for the buff-handler boundary test");
            if (healingConsumableType > ItemID.None)
            {
                Item originalSlot = _avatar.inventory[1] == null
                    ? new Item()
                    : _avatar.inventory[1].Clone();
                try
                {
                    _avatar.inventory[1] = new Item(healingConsumableType, 1);
                    AgentActionResult healingResult = AgentItemActionSystem.TryExecute(
                        _avatar, 1, 0, 0);
                    Require(healingResult.Status == AgentActionStatus.Unsupported &&
                        _avatar.inventory[1].stack == 1,
                        "Stage 5 leaves healing consumables to the survival system");
                }
                finally
                {
                    _avatar.inventory[1] = originalSlot;
                    _avatar.CaptureCharacterState(_avatar.Brain.Character);
                }
            }
        }

        private static void TestInventoryStateCapture()
        {
            Item original = _avatar.inventory[0] == null
                ? new Item()
                : _avatar.inventory[0].Clone();

            try
            {
                _avatar.inventory[0] = new Item(ItemID.Wood, 7);
                bool changed = _avatar.CaptureCharacterState(_avatar.Brain.Character);
                AgentItemStack captured = _avatar.Brain.Character.GetInventorySlot(0);
                Require(
                    changed && captured.ItemType == ItemID.Wood && captured.Stack == 7,
                    "runtime Player inventory changes are captured by the agent");
            }
            finally
            {
                _avatar.inventory[0] = original;
                _avatar.CaptureCharacterState(_avatar.Brain.Character);
            }
        }


        private sealed class RuntimeWoodActionHandler : IAgentItemActionHandler
        {
            private readonly string _id;
            private readonly int _priority;
            public static string LastExecutedId;

            public RuntimeWoodActionHandler(string id, int priority)
            {
                _id = id;
                _priority = priority;
            }

            public string Id => _id;
            public int Priority => _priority;

            public bool CanExecute(AgentActionContext context)
            {
                return context != null && context.Item != null &&
                    !context.Item.IsAir && context.Item.type == ItemID.Wood;
            }

            public AgentActionResult Execute(AgentActionContext context)
            {
                LastExecutedId = _id;
                return AgentActionResult.Success(
                    "wood action routed to " + _id + " at " + context.TargetX + "," + context.TargetY);
            }
        }

        private static void TestItemActionRegistry()
        {
            Item original = _avatar.inventory[0] == null
                ? new Item()
                : _avatar.inventory[0].Clone();
            const string highId = "oriaai.runtime-test.wood.high";
            const string lowId = "oriaai.runtime-test.wood.low";

            try
            {
                _avatar.inventory[0] = new Item(ItemID.Wood, 1);
                var high = new RuntimeWoodActionHandler(highId, 100);
                var low = new RuntimeWoodActionHandler(lowId, 10);
                RuntimeWoodActionHandler.LastExecutedId = null;

                Require(AgentItemActionSystem.RegisterHandler(low),
                    "Stage 5 item action handler registration");
                Require(AgentItemActionSystem.RegisterHandler(high),
                    "Stage 5 second item action handler registration");
                Require(!AgentItemActionSystem.RegisterHandler(
                    new RuntimeWoodActionHandler(highId, 500)),
                    "Stage 5 duplicate action handler IDs are rejected");

                AgentActionResult result = AgentItemActionSystem.TryExecute(_avatar, 0, 123, 456);
                Require(result != null && result.Succeeded &&
                    result.HandlerId == highId &&
                    RuntimeWoodActionHandler.LastExecutedId == highId,
                    "Stage 5 action dispatch chooses highest priority handler");

                AgentActionResult invalidSlot = AgentItemActionSystem.TryExecute(
                    _avatar, AgentCharacter.InventorySlotCount, 123, 456);
                Require(invalidSlot.Status == AgentActionStatus.Rejected,
                    "Stage 5 action dispatch rejects non-inventory slots");
                Require(AgentItemActionSystem.UnregisterHandler(highId) &&
                    AgentItemActionSystem.UnregisterHandler(lowId),
                    "Stage 5 action handlers can be unregistered");

                const string externalId = "samplemod.runtime-test.wood";
                var external = new RuntimeWoodActionHandler(externalId, 500);
                Require(AgentItemActionSystem.RegisterHandler(external),
                    "Stage 5 accepts an adapter registered by another mod");
                AgentItemActionSystem.RegisterBuiltInHandlers();
                Require(AgentItemActionSystem.HandlerCount == 8,
                    "Stage 5 built-in registration preserves an earlier third-party adapter without duplicates");

                RuntimeWoodActionHandler.LastExecutedId = null;
                AgentActionResult externalResult = AgentItemActionSystem.TryExecute(
                    _avatar, 0, 789, 321);
                Require(externalResult.Succeeded &&
                    externalResult.HandlerId == externalId &&
                    RuntimeWoodActionHandler.LastExecutedId == externalId,
                    "Stage 5 dispatches an external adapter after built-in initialization");
                Require(AgentItemActionSystem.UnregisterHandler(externalId),
                    "Stage 5 lets an external mod unregister its own adapter");
            }
            finally
            {
                AgentItemActionSystem.UnregisterHandler(highId);
                AgentItemActionSystem.UnregisterHandler(lowId);
                AgentItemActionSystem.UnregisterHandler("samplemod.runtime-test.wood");
                _avatar.inventory[0] = original;
                _avatar.CaptureCharacterState(_avatar.Brain.Character);
                RuntimeWoodActionHandler.LastExecutedId = null;
            }
        }

        private sealed class RuntimeTileActionHandler : IAgentTileActionHandler
        {
            private readonly string _id;
            private readonly int _priority;
            public static string LastExecutedId;

            public RuntimeTileActionHandler(string id, int priority)
            {
                _id = id;
                _priority = priority;
            }

            public string Id => _id;
            public int Priority => _priority;

            public bool CanExecute(AgentTileActionContext context) =>
                context != null && !context.TargetTile.HasTile;

            public AgentTileActionResult Execute(AgentTileActionContext context)
            {
                LastExecutedId = _id;
                return AgentTileActionResult.Success(
                    0, "tile action routed to " + _id + " at " +
                    context.TargetX + "," + context.TargetY);
            }
        }

        private static void TestSafeLootCategoryFilter()
        {
            Item materialSample = new Item(ItemID.DirtBlock, 1);
            Require(AgentLootSystem.IsSafePassiveLootItem(materialSample),
                "Stage 5 accepts non-combat building materials for passive collection");

            Item damageTagged = new Item(ItemID.DirtBlock, 1);
            damageTagged.damage = 1;
            Require(!AgentLootSystem.IsSafePassiveLootItem(damageTagged),
                "Stage 5 excludes damage-tagged items from passive collection");

            Item ammoTagged = new Item(ItemID.DirtBlock, 1);
            ammoTagged.ammo = 1;
            Require(!AgentLootSystem.IsSafePassiveLootItem(ammoTagged),
                "Stage 5 excludes ammunition-tagged items from passive collection");

            Item ammoUser = new Item(ItemID.DirtBlock, 1);
            ammoUser.useAmmo = 1;
            Require(!AgentLootSystem.IsSafePassiveLootItem(ammoUser),
                "Stage 5 excludes ammo-using items from passive collection");
        }

        private static void TestTileActionRegistry()
        {
            const string highId = "oriaai.runtime-test.tile.high";
            const string lowId = "oriaai.runtime-test.tile.low";
            const string externalId = "samplemod.runtime-test.tile";
            int targetX = Math.Max(5, Math.Min(
                Main.maxTilesX - 5, (int)(_avatar.Center.X / 16f) + 2));
            int targetY = Math.Max(5, Math.Min(
                Main.maxTilesY - 5, (int)((_avatar.position.Y + _avatar.height) / 16f) - 2));

            try
            {
                ClearPlacementTestTile(targetX, targetY);
                RuntimeTileActionHandler.LastExecutedId = null;
                Require(AgentTileActionSystem.RegisterHandler(
                    new RuntimeTileActionHandler(lowId, 10)),
                    "Stage 5 registers tile-action handlers");
                Require(AgentTileActionSystem.RegisterHandler(
                    new RuntimeTileActionHandler(highId, 100)),
                    "Stage 5 registers a second tile-action handler");
                Require(!AgentTileActionSystem.RegisterHandler(
                    new RuntimeTileActionHandler(highId, 500)),
                    "Stage 5 rejects duplicate tile-action handler IDs");

                AgentTileActionResult result = AgentTileActionSystem.TryExecute(
                    _avatar, targetX, targetY);
                Require(result.Succeeded && result.HandlerId == highId &&
                    RuntimeTileActionHandler.LastExecutedId == highId,
                    "Stage 5 dispatches tile actions by priority");

                Require(AgentTileActionSystem.RegisterHandler(
                    new RuntimeTileActionHandler(externalId, 500)),
                    "Stage 5 accepts a third-party tile-action adapter");
                AgentTileActionSystem.RegisterBuiltInHandlers();
                Require(AgentTileActionSystem.HandlerCount == 5,
                    "Stage 5 built-in tile-action registration preserves earlier third-party adapters");

                RuntimeTileActionHandler.LastExecutedId = null;
                AgentTileActionResult externalResult = AgentTileActionSystem.TryExecute(
                    _avatar, targetX, targetY);
                Require(externalResult.Succeeded && externalResult.HandlerId == externalId &&
                    RuntimeTileActionHandler.LastExecutedId == externalId,
                    "Stage 5 dispatches third-party tile adapters after built-in initialization");
                Require(AgentTileActionSystem.UnregisterHandler(externalId) &&
                    AgentTileActionSystem.UnregisterHandler(highId) &&
                    AgentTileActionSystem.UnregisterHandler(lowId),
                    "Stage 5 unregisters owned tile-action adapters");
            }
            finally
            {
                AgentTileActionSystem.UnregisterHandler(externalId);
                AgentTileActionSystem.UnregisterHandler(highId);
                AgentTileActionSystem.UnregisterHandler(lowId);
                RuntimeTileActionHandler.LastExecutedId = null;
            }
        }

        private static void TestVanillaChestTileAction()
        {
            Vector2 originalPosition = _avatar.position;
            int chestX = Math.Max(24, Math.Min(
                Main.maxTilesX - 12, (int)(_avatar.Center.X / 16f) + 8));
            int chestY = Math.Max(10, Math.Min(
                Main.maxTilesY - 12, (int)((_avatar.position.Y + _avatar.height) / 16f) - 2));
            var snapshots = new List<TileSnapshot>();
            for (int dx = 0; dx < 2; dx++)
                for (int dy = 0; dy < 2; dy++)
                    snapshots.Add(CaptureTile(chestX + dx, chestY + dy));

            int chestIndex = -1;
            Chest originalChest = null;
            int originalAvatarChest = _avatar.chest;
            AgentItemStack[] oldInventory = new AgentItemStack[AgentCharacter.InventorySlotCount];
            for (int slot = 0; slot < oldInventory.Length; slot++)
                oldInventory[slot] = _avatar.Brain.Character.GetInventorySlot(slot);

            try
            {
                foreach (TileSnapshot snapshot in snapshots)
                    ClearPlacementTestTile(snapshot.X, snapshot.Y);

                for (int dx = 0; dx < 2; dx++)
                    for (int dy = 0; dy < 2; dy++)
                    {
                        Tile tile = Framing.GetTileSafely(chestX + dx, chestY + dy);
                        tile.HasTile = true;
                        tile.TileType = TileID.Containers;
                        tile.TileFrameX = (short)(dx * 18);
                        tile.TileFrameY = (short)(dy * 18);
                        tile.Slope = SlopeType.Solid;
                        tile.IsHalfBlock = false;
                        tile.HasActuator = false;
                        tile.IsActuated = false;
                        tile.LiquidAmount = 0;
                    }

                chestIndex = Chest.CreateChest(chestX, chestY);
                Require(chestIndex >= 0 && chestIndex < Main.chest.Length,
                    "Stage 5 creates a vanilla chest fixture for tile-action tests");
                if (chestIndex < 0 || chestIndex >= Main.chest.Length)
                    return;

                Chest chest = Main.chest[chestIndex];
                originalChest = null;
                Require(chest != null && chest.item != null &&
                    chest.x == chestX && chest.y == chestY,
                    "Stage 5 registers chest tile entity at its top-left tile");
                if (chest == null || chest.item == null)
                    return;

                chest.item[0] = new Item(ItemID.Wood, 25);
                chest.item[1] = new Item(ItemID.Torch, 4);

                int woodBefore = _avatar.Brain.Character.CountItem(ItemID.Wood);
                int torchBefore = _avatar.Brain.Character.CountItem(ItemID.Torch);

                _avatar.position = new Vector2(
                    (chestX - 20) * 16f,
                    (chestY - 2) * 16f);
                AgentTileActionResult outOfReach = AgentTileActionSystem.TryExecute(
                    _avatar, chestX, chestY);
                Require(outOfReach.Status == AgentTileActionStatus.Rejected &&
                    chest.item[0].stack == 25 &&
                    _avatar.Brain.Character.CountItem(ItemID.Wood) == woodBefore,
                    "Stage 5 rejects chest interactions outside Terraria reach without transferring items");

                _avatar.position = new Vector2(
                    (chestX - 4) * 16f,
                    (chestY - 2) * 16f);
                _avatar.chest = chestIndex;
                AgentTileActionResult openChest = AgentTileActionSystem.TryExecute(
                    _avatar, chestX, chestY);
                Require(openChest.Status == AgentTileActionStatus.Rejected &&
                    chest.item[0].stack == 25,
                    "Stage 5 refuses to loot a chest currently open by a Player");
                _avatar.chest = -1;

                AgentTileActionResult result = AgentTileActionSystem.TryExecute(
                    _avatar, chestX, chestY);
                Require(result.Succeeded &&
                    result.HandlerId == "oriaai.vanilla.loot-chest" &&
                    result.ItemsTransferred == 29,
                    "Stage 5 loots a nearby vanilla chest through the tile-action registry");
                Require(_avatar.Brain.Character.CountItem(ItemID.Wood) == woodBefore + 25 &&
                    _avatar.Brain.Character.CountItem(ItemID.Torch) == torchBefore + 4,
                    "Stage 5 chest loot is added to the agent's own inventory");
                Require(chest.item[0].IsAir && chest.item[1].IsAir &&
                    _avatar.Brain.Character.HasSearchedChest(chestX, chestY),
                    "Stage 5 synchronizes chest item removal and records the searched tile entity");

                AgentTileActionResult repeat = AgentTileActionSystem.TryExecute(
                    _avatar, chestX, chestY);
                Require(repeat.Succeeded && repeat.ItemsTransferred == 0,
                    "Stage 5 does not transfer the same chest contents twice");
            }
            finally
            {
                if (chestIndex >= 0 && Main.chest != null &&
                    chestIndex < Main.chest.Length)
                    Main.chest[chestIndex] = originalChest;
                for (int slot = 0; slot < oldInventory.Length; slot++)
                {
                    AgentItemStack item = oldInventory[slot];
                    _avatar.Brain.Character.SetInventorySlot(
                        slot, item.ItemType, item.Stack, item.Prefix);
                }
                _avatar.SynchronizeCharacter(_avatar.Brain.Character);
                foreach (TileSnapshot snapshot in snapshots)
                    RestoreTile(snapshot);
                _avatar.position = originalPosition;
                _avatar.chest = originalAvatarChest;
                if (Main.netMode == NetmodeID.Server)
                    foreach (TileSnapshot snapshot in snapshots)
                        NetMessage.SendTileSquare(-1, snapshot.X, snapshot.Y, 1, 1);
            }
        }

        private static void TestVanillaPlacementActions()
        {
            Item originalBlock = _avatar.inventory[0] == null
                ? new Item()
                : _avatar.inventory[0].Clone();
            Item originalWall = _avatar.inventory[1] == null
                ? new Item()
                : _avatar.inventory[1].Clone();
            Item originalFurniture = _avatar.inventory[2] == null
                ? new Item()
                : _avatar.inventory[2].Clone();
            Item originalPlatform = _avatar.inventory[3] == null
                ? new Item()
                : _avatar.inventory[3].Clone();
            Item originalTorch = _avatar.inventory[4] == null
                ? new Item()
                : _avatar.inventory[4].Clone();
            Vector2 originalPosition = _avatar.position;

            int centerX = Math.Max(8, Math.Min(Main.maxTilesX - 10,
                (int)(_avatar.Center.X / 16f)));
            int feetY = Math.Max(8, Math.Min(Main.maxTilesY - 10,
                (int)((_avatar.position.Y + _avatar.height) / 16f)));
            int blockX = centerX + 2;
            int wallX = centerX + 3;
            int unsupportedObjectX = centerX + 4;
            int platformX = centerX + 5;
            int torchLeft = centerX + 10;
            int torchFloorY = feetY;
            int targetY = feetY - 1;

            Item workbenchSample = new Item(ItemID.WorkBench, 2);
            TileObjectData furnitureData = TileObjectData.GetTileData(
                workbenchSample.createTile, workbenchSample.placeStyle);
            bool hasFurnitureData = furnitureData != null &&
                furnitureData.Width > 0 && furnitureData.Height > 0 &&
                furnitureData.Origin.X >= 0 && furnitureData.Origin.Y >= 0 &&
                furnitureData.Origin.X < furnitureData.Width &&
                furnitureData.Origin.Y < furnitureData.Height;
            Require(hasFurnitureData,
                "Stage 5 resolves vanilla workbench tile-object dimensions and origin");

            int furnitureLeft = centerX + 6;
            int furnitureFloorY = feetY;
            int furnitureTop = hasFurnitureData
                ? furnitureFloorY - furnitureData.Height
                : furnitureFloorY - 1;
            int furnitureOriginX = hasFurnitureData
                ? furnitureLeft + furnitureData.Origin.X
                : furnitureLeft;
            int furnitureOriginY = hasFurnitureData
                ? furnitureTop + furnitureData.Origin.Y
                : furnitureTop;

            Item torchSample = new Item(ItemID.Torch, 2);
            TileObjectData torchData = TileObjectData.GetTileData(
                torchSample.createTile, torchSample.placeStyle);
            bool hasTorchData = torchData != null &&
                torchData.Width > 0 && torchData.Height > 0 &&
                torchData.Origin.X >= 0 && torchData.Origin.Y >= 0 &&
                torchData.Origin.X < torchData.Width &&
                torchData.Origin.Y < torchData.Height;
            Require(hasTorchData,
                "Stage 5 resolves vanilla torch tile-object dimensions and origin");

            int torchTop = hasTorchData
                ? torchFloorY - torchData.Height
                : torchFloorY - 1;
            int torchOriginX = hasTorchData
                ? torchLeft + torchData.Origin.X
                : torchLeft;
            int torchOriginY = hasTorchData
                ? torchTop + torchData.Origin.Y
                : torchTop;

            var snapshots = new List<TileSnapshot>
            {
                CaptureTile(blockX, targetY),
                CaptureTile(wallX, targetY),
                CaptureTile(unsupportedObjectX, targetY),
                CaptureTile(platformX, targetY)
            };
            var furnitureSnapshots = new List<TileSnapshot>();
            if (hasFurnitureData)
            {
                for (int x = furnitureLeft; x < furnitureLeft + furnitureData.Width; x++)
                    for (int y = furnitureTop; y <= furnitureFloorY; y++)
                        furnitureSnapshots.Add(CaptureTile(x, y));
            }

            var torchSnapshots = new List<TileSnapshot>();
            if (hasTorchData)
            {
                for (int x = torchLeft; x < torchLeft + torchData.Width; x++)
                    for (int y = torchTop; y <= torchFloorY; y++)
                        torchSnapshots.Add(CaptureTile(x, y));
            }

            try
            {
                foreach (TileSnapshot snapshot in snapshots)
                    ClearPlacementTestTile(snapshot.X, snapshot.Y);
                foreach (TileSnapshot snapshot in furnitureSnapshots)
                    ClearPlacementTestTile(snapshot.X, snapshot.Y);
                foreach (TileSnapshot snapshot in torchSnapshots)
                    ClearPlacementTestTile(snapshot.X, snapshot.Y);

                if (hasFurnitureData)
                    for (int x = furnitureLeft; x < furnitureLeft + furnitureData.Width; x++)
                    {
                        Tile floor = Framing.GetTileSafely(x, furnitureFloorY);
                        floor.HasTile = true;
                        floor.TileType = TileID.Dirt;
                        floor.TileFrameX = 0;
                        floor.TileFrameY = 0;
                        floor.Slope = SlopeType.Solid;
                        floor.IsHalfBlock = false;
                        floor.HasActuator = false;
                        floor.IsActuated = false;
                    }

                _avatar.inventory[0] = new Item(ItemID.DirtBlock, 2);
                AgentActionResult blockResult = AgentItemActionSystem.TryExecute(
                    _avatar, 0, blockX, targetY);
                Tile placedBlock = Framing.GetTileSafely(blockX, targetY);
                Require(blockResult.Succeeded &&
                    blockResult.HandlerId == "oriaai.vanilla.place-solid-block" &&
                    placedBlock.HasTile && placedBlock.TileType == TileID.Dirt,
                    "Stage 5 places a vanilla solid block through the terrain handler");
                Require(_avatar.inventory[0].stack == 1 &&
                    _avatar.Brain.Character.GetInventorySlot(0).Stack == 1,
                    "Stage 5 consumes one placed block and captures the agent inventory");

                int wallItemType = ItemID.None;
                for (int itemType = 1; itemType < ItemLoader.ItemCount; itemType++)
                {
                    Item sample = ContentSamples.ItemsByType[itemType];
                    if (sample != null && !sample.IsAir && sample.consumable &&
                        sample.createWall > 0 && sample.createWall < WallLoader.WallCount)
                    {
                        wallItemType = itemType;
                        break;
                    }
                }

                Require(wallItemType > ItemID.None,
                    "Stage 5 finds a vanilla placeable wall fixture");
                if (wallItemType > ItemID.None)
                {
                    _avatar.inventory[1] = new Item(wallItemType, 2);
                    int expectedWall = _avatar.inventory[1].createWall;
                    AgentActionResult wallResult = AgentItemActionSystem.TryExecute(
                        _avatar, 1, wallX, targetY);
                    Tile placedWall = Framing.GetTileSafely(wallX, targetY);
                    Require(wallResult.Succeeded &&
                        wallResult.HandlerId == "oriaai.vanilla.place-wall" &&
                        placedWall.WallType == expectedWall,
                        "Stage 5 places a vanilla wall through the wall handler");
                    Require(_avatar.inventory[1].stack == 1 &&
                        _avatar.Brain.Character.GetInventorySlot(1).Stack == 1,
                        "Stage 5 consumes one placed wall and captures the agent inventory");
                }

                int chestItemType = ItemID.None;
                for (int itemType = 1; itemType < ItemLoader.ItemCount; itemType++)
                {
                    Item sample = ContentSamples.ItemsByType[itemType];
                    if (sample != null && !sample.IsAir && sample.consumable &&
                        sample.createTile == TileID.Containers &&
                        TileLoader.GetTile(sample.createTile) == null)
                    {
                        chestItemType = itemType;
                        break;
                    }
                }

                Require(chestItemType > ItemID.None,
                    "Stage 5 finds a vanilla container item outside the furniture whitelist");
                if (chestItemType > ItemID.None)
                {
                    _avatar.inventory[2] = new Item(chestItemType, 1);
                    AgentActionResult unsupportedObjectResult = AgentItemActionSystem.TryExecute(
                        _avatar, 2, unsupportedObjectX, targetY);
                    Require(unsupportedObjectResult.Status == AgentActionStatus.Unsupported &&
                        _avatar.inventory[2].stack == 1 &&
                        !Framing.GetTileSafely(unsupportedObjectX, targetY).HasTile,
                        "Stage 5 rejects containers instead of treating all multi-tile objects as furniture");
                }

                int platformItemType = ItemID.None;
                for (int itemType = 1; itemType < ItemLoader.ItemCount; itemType++)
                {
                    Item sample = ContentSamples.ItemsByType[itemType];
                    if (sample != null && !sample.IsAir && sample.consumable &&
                        sample.createTile == TileID.Platforms &&
                        TileLoader.GetTile(sample.createTile) == null)
                    {
                        platformItemType = itemType;
                        break;
                    }
                }

                Require(platformItemType > ItemID.None,
                    "Stage 5 finds a vanilla platform item");
                if (platformItemType > ItemID.None)
                {
                    _avatar.position = new Vector2(
                        platformX * 16f - _avatar.width - 32f,
                        targetY * 16f - _avatar.height - 2f);
                    _avatar.inventory[3] = new Item(platformItemType, 2);

                    AgentActionResult platformResult = AgentItemActionSystem.TryExecute(
                        _avatar, 3, platformX, targetY);
                    Tile placedPlatform = Framing.GetTileSafely(platformX, targetY);
                    Require(platformResult.Succeeded &&
                        platformResult.HandlerId == "oriaai.vanilla.place-platform" &&
                        placedPlatform.HasTile &&
                        placedPlatform.TileType == TileID.Platforms,
                        "Stage 5 places a vanilla platform through the dedicated handler");
                    Require(_avatar.inventory[3].stack == 1 &&
                        _avatar.Brain.Character.GetInventorySlot(3).Stack == 1,
                        "Stage 5 consumes one platform and captures the agent inventory");

                    AgentActionResult occupiedPlatformResult = AgentItemActionSystem.TryExecute(
                        _avatar, 3, platformX, targetY);
                    Require(occupiedPlatformResult.Status == AgentActionStatus.Rejected &&
                        _avatar.inventory[3].stack == 1,
                        "Stage 5 refuses to overwrite an occupied platform cell");
                }

                if (hasTorchData)
                {
                    for (int x = torchLeft; x < torchLeft + torchData.Width; x++)
                    {
                        Tile floor = Framing.GetTileSafely(x, torchFloorY);
                        floor.HasTile = true;
                        floor.TileType = TileID.Dirt;
                        floor.TileFrameX = 0;
                        floor.TileFrameY = 0;
                        floor.Slope = SlopeType.Solid;
                        floor.IsHalfBlock = false;
                        floor.HasActuator = false;
                        floor.IsActuated = false;
                    }

                    _avatar.position = new Vector2(
                        torchLeft * 16f - _avatar.width - 16f,
                        torchFloorY * 16f - _avatar.height - 2f);
                    _avatar.inventory[4] = new Item(ItemID.Torch, 2);

                    AgentActionResult torchResult = AgentItemActionSystem.TryExecute(
                        _avatar, 4, torchOriginX, torchOriginY);
                    bool completeTorchFootprint = true;
                    for (int x = torchLeft; x < torchLeft + torchData.Width; x++)
                        for (int y = torchTop; y < torchTop + torchData.Height; y++)
                        {
                            Tile placed = Framing.GetTileSafely(x, y);
                            if (!placed.HasTile || placed.TileType != TileID.Torches)
                                completeTorchFootprint = false;
                        }

                    Require(torchResult.Succeeded &&
                        torchResult.HandlerId == "oriaai.vanilla.place-torch" &&
                        completeTorchFootprint,
                        "Stage 5 places a vanilla torch and verifies its complete footprint");
                    Require(_avatar.inventory[4].stack == 1 &&
                        _avatar.Brain.Character.GetInventorySlot(4).Stack == 1,
                        "Stage 5 consumes one torch and captures the agent inventory");

                    AgentActionResult occupiedTorchResult = AgentItemActionSystem.TryExecute(
                        _avatar, 4, torchOriginX, torchOriginY);
                    Require(occupiedTorchResult.Status == AgentActionStatus.Rejected &&
                        _avatar.inventory[4].stack == 1,
                        "Stage 5 refuses to overwrite an occupied torch footprint");
                }

                if (hasFurnitureData)
                {
                    _avatar.position = new Vector2(
                        furnitureLeft * 16f - _avatar.width - 16f,
                        furnitureFloorY * 16f - _avatar.height - 2f);
                    _avatar.inventory[2] = new Item(ItemID.WorkBench, 2);

                    AgentActionResult furnitureResult = AgentItemActionSystem.TryExecute(
                        _avatar, 2, furnitureOriginX, furnitureOriginY);
                    bool completeFootprint = true;
                    for (int x = furnitureLeft; x < furnitureLeft + furnitureData.Width; x++)
                        for (int y = furnitureTop; y < furnitureTop + furnitureData.Height; y++)
                        {
                            Tile placed = Framing.GetTileSafely(x, y);
                            if (!placed.HasTile || placed.TileType != TileID.WorkBenches)
                                completeFootprint = false;
                        }

                    Require(furnitureResult.Succeeded &&
                        furnitureResult.HandlerId == "oriaai.vanilla.place-furniture" &&
                        completeFootprint,
                        "Stage 5 places a vanilla workbench and verifies its complete footprint");
                    Require(_avatar.inventory[2].stack == 1 &&
                        _avatar.Brain.Character.GetInventorySlot(2).Stack == 1,
                        "Stage 5 consumes one furniture item and captures the agent inventory");

                    AgentActionResult occupiedFurnitureResult = AgentItemActionSystem.TryExecute(
                        _avatar, 2, furnitureOriginX, furnitureOriginY);
                    Require(occupiedFurnitureResult.Status == AgentActionStatus.Rejected &&
                        _avatar.inventory[2].stack == 1,
                        "Stage 5 refuses to overwrite an occupied furniture footprint");
                }
            }
            finally
            {
                foreach (TileSnapshot snapshot in snapshots)
                    RestoreTile(snapshot);
                foreach (TileSnapshot snapshot in furnitureSnapshots)
                    RestoreTile(snapshot);
                foreach (TileSnapshot snapshot in torchSnapshots)
                    RestoreTile(snapshot);

                _avatar.position = originalPosition;
                _avatar.inventory[0] = originalBlock;
                _avatar.inventory[1] = originalWall;
                _avatar.inventory[2] = originalFurniture;
                _avatar.inventory[3] = originalPlatform;
                _avatar.inventory[4] = originalTorch;
                _avatar.CaptureCharacterState(_avatar.Brain.Character);
                if (Main.netMode == NetmodeID.Server)
                {
                    foreach (TileSnapshot snapshot in snapshots)
                        NetMessage.SendTileSquare(-1, snapshot.X, snapshot.Y, 1, 1);
                    foreach (TileSnapshot snapshot in furnitureSnapshots)
                        NetMessage.SendTileSquare(-1, snapshot.X, snapshot.Y, 1, 1);
                    foreach (TileSnapshot snapshot in torchSnapshots)
                        NetMessage.SendTileSquare(-1, snapshot.X, snapshot.Y, 1, 1);
                }
            }
        }

        private static void TestVanillaCraftingStationAction()
        {
            Item originalStation = _avatar.inventory[3] == null
                ? new Item()
                : _avatar.inventory[3].Clone();
            Item originalMythrilAnvil = _avatar.inventory[5] == null
                ? new Item()
                : _avatar.inventory[5].Clone();
            Vector2 originalPosition = _avatar.position;

            int centerX = Math.Max(8, Math.Min(Main.maxTilesX - 16,
                (int)(_avatar.Center.X / 16f)));
            int floorY = Math.Max(8, Math.Min(Main.maxTilesY - 8,
                (int)((_avatar.position.Y + _avatar.height) / 16f)));
            Item furnaceSample = new Item(ItemID.Furnace, 2);
            TileObjectData data = TileObjectData.GetTileData(
                furnaceSample.createTile, furnaceSample.placeStyle);
            bool validData = data != null && data.Width > 0 && data.Height > 0 &&
                data.Origin.X >= 0 && data.Origin.Y >= 0 &&
                data.Origin.X < data.Width && data.Origin.Y < data.Height;
            Require(validData,
                "Stage 5 resolves vanilla furnace station dimensions and origin");
            if (!validData)
                return;

            int left = centerX + 6;
            int top = floorY - data.Height;
            int originX = left + data.Origin.X;
            int originY = top + data.Origin.Y;
            var snapshots = new List<TileSnapshot>();
            for (int x = left; x < left + data.Width; x++)
                for (int y = top; y <= floorY; y++)
                    snapshots.Add(CaptureTile(x, y));

            try
            {
                foreach (TileSnapshot snapshot in snapshots)
                    ClearPlacementTestTile(snapshot.X, snapshot.Y);

                for (int x = left; x < left + data.Width; x++)
                {
                    Tile floor = Framing.GetTileSafely(x, floorY);
                    floor.HasTile = true;
                    floor.TileType = TileID.Dirt;
                    floor.TileFrameX = 0;
                    floor.TileFrameY = 0;
                    floor.Slope = SlopeType.Solid;
                    floor.IsHalfBlock = false;
                    floor.HasActuator = false;
                    floor.IsActuated = false;
                }

                _avatar.position = new Vector2(
                    left * 16f - _avatar.width - 16f,
                    floorY * 16f - _avatar.height - 2f);
                _avatar.inventory[3] = new Item(ItemID.Furnace, 2);

                AgentActionResult result = AgentItemActionSystem.TryExecute(
                    _avatar, 3, originX, originY);
                bool completeFootprint = true;
                for (int x = left; x < left + data.Width; x++)
                    for (int y = top; y < top + data.Height; y++)
                    {
                        Tile placed = Framing.GetTileSafely(x, y);
                        if (!placed.HasTile || placed.TileType != furnaceSample.createTile)
                            completeFootprint = false;
                    }

                Require(result.Succeeded &&
                    result.HandlerId == "oriaai.vanilla.place-crafting-station" &&
                    completeFootprint,
                    "Stage 5 places a vanilla furnace and verifies its complete footprint");
                Require(_avatar.inventory[3].stack == 1 &&
                    _avatar.Brain.Character.GetInventorySlot(3).Stack == 1,
                    "Stage 5 consumes one crafting station and captures the agent inventory");

                Vector2 stationApproachPosition = _avatar.position;
                bool nearbyStationUsable =
                    AgentVanillaCraftingStationInteractionHandler.HasAnyRequiredStation(
                        _avatar, new[] { TileID.Furnaces });
                Require(nearbyStationUsable,
                    "Stage 5 activates vanilla crafting-station adjacency through Player.AdjTiles");

                _avatar.position = new Vector2(
                    (left + 24) * 16f,
                    stationApproachPosition.Y);
                bool remoteStationUsable =
                    AgentVanillaCraftingStationInteractionHandler.HasAnyRequiredStation(
                        _avatar, new[] { TileID.Furnaces });
                Require(!remoteStationUsable,
                    "Stage 5 does not activate a crafting station outside Terraria adjacency range");
                _avatar.position = stationApproachPosition;

                AgentActionResult occupiedResult = AgentItemActionSystem.TryExecute(
                    _avatar, 3, originX, originY);
                Require(occupiedResult.Status == AgentActionStatus.Rejected &&
                    _avatar.inventory[3].stack == 1,
                    "Stage 5 refuses to overwrite an occupied crafting-station footprint");

                Item mythrilAnvilSample = new Item(ItemID.MythrilAnvil, 1);
                _avatar.inventory[5] = mythrilAnvilSample;
                AgentActionResult mythrilAnvilResult = AgentItemActionSystem.TryExecute(
                    _avatar, 5, -1, -1);
                Require(mythrilAnvilSample.createTile == TileID.MythrilAnvil &&
                    mythrilAnvilResult.Status == AgentActionStatus.Rejected &&
                    mythrilAnvilResult.HandlerId == "oriaai.vanilla.place-crafting-station" &&
                    _avatar.inventory[5].stack == 1,
                    "Stage 5 recognizes Mythril/Orichalcum Anvil as a supported station without consuming it for an invalid target");
            }
            finally
            {
                foreach (TileSnapshot snapshot in snapshots)
                    RestoreTile(snapshot);
                _avatar.position = originalPosition;
                _avatar.inventory[3] = originalStation;
                _avatar.inventory[5] = originalMythrilAnvil;
                _avatar.CaptureCharacterState(_avatar.Brain.Character);
                if (Main.netMode == NetmodeID.Server)
                    foreach (TileSnapshot snapshot in snapshots)
                        NetMessage.SendTileSquare(-1, snapshot.X, snapshot.Y, 1, 1);
            }
        }

        private static void TestStage6NonCombatItemDataPersistence()
        {
            var sourceItem = new Item(ItemID.Mushroom, 5);
            sourceItem.GetGlobalItem<AgentRuntimeTestGlobalItem>().PersistenceMarker = 7342;

            var source = new AgentCharacter("Stage 6 mod item data fixture");
            Require(source.SetInventorySlot(0, sourceItem),
                "Stage 6 stores a non-combat item with per-entity GlobalItem data");

            // Mutate an existing per-entity GlobalItem without changing the
            // vanilla item type, stack or prefix. The data fingerprint must
            // make the agent state dirty so a later network snapshot carries it.
            sourceItem.GetGlobalItem<AgentRuntimeTestGlobalItem>().PersistenceMarker = 9876;
            Require(source.SetInventorySlot(0, sourceItem),
                "Stage 6 detects changes to per-item GlobalItem data");

            TagCompound saved = source.Save();
            var loaded = new AgentCharacter();
            loaded.Load(saved);
            Item loadedItem = loaded.GetInventorySlot(0).CreateItem();
            int loadedMarker = loadedItem.GetGlobalItem<AgentRuntimeTestGlobalItem>().PersistenceMarker;
            Require(loadedItem.type == ItemID.Mushroom && loadedItem.stack == 5 &&
                loadedMarker == 9876,
                "Stage 6 preserves non-combat GlobalItem data through world save/load");

            var utilityAccessorySource = new AgentCharacter("Stage 6 utility accessory data fixture");
            var utilityAccessory = new Item(ItemID.LuckyHorseshoe, 1);
            utilityAccessory.GetGlobalItem<AgentRuntimeTestGlobalItem>().PersistenceMarker = 4680;
            Require(AgentItemStack.CanPreserveItemData(utilityAccessory) &&
                utilityAccessorySource.SetInventorySlot(0, utilityAccessory),
                "Stage 6 retains serialized instance data for safe utility accessories");
            TagCompound utilityAccessorySave = utilityAccessorySource.Save();
            var utilityAccessoryLoaded = new AgentCharacter();
            utilityAccessoryLoaded.Load(utilityAccessorySave);
            Item restoredUtilityAccessory = utilityAccessoryLoaded.GetInventorySlot(0).CreateItem();
            Require(restoredUtilityAccessory.type == ItemID.LuckyHorseshoe &&
                restoredUtilityAccessory.GetGlobalItem<AgentRuntimeTestGlobalItem>().PersistenceMarker == 4680,
                "Stage 6 preserves utility accessory GlobalItem data through world save/load");

            using (var stream = new MemoryStream())
            {
                using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
                    source.WriteNetState(writer);

                stream.Position = 0;
                var networkClone = new AgentCharacter();
                using (var reader = new BinaryReader(stream, Encoding.UTF8, true))
                    networkClone.ReadNetState(reader);

                Item networkItem = networkClone.GetInventorySlot(0).CreateItem();
                int networkMarker = networkItem.GetGlobalItem<AgentRuntimeTestGlobalItem>().PersistenceMarker;
                Require(networkItem.type == ItemID.Mushroom && networkItem.stack == 5 &&
                    networkMarker == 9876,
                    "Stage 6 preserves non-combat GlobalItem data through network snapshots");
            }

            var craftedItem = new Item(ItemID.Mushroom, 2);
            craftedItem.GetGlobalItem<AgentRuntimeTestGlobalItem>().PersistenceMarker = 2468;
            Item clonedCraftedItem = craftedItem.Clone();
            int clonedMarker = clonedCraftedItem.GetGlobalItem<AgentRuntimeTestGlobalItem>().PersistenceMarker;
            Require(clonedMarker == 2468,
                "Stage 6 Item.Clone retains per-entity GlobalItem data");
            var craftedInventory = new AgentCharacter();
            Require(craftedInventory.TryAddItemExact(craftedItem),
                "Stage 6 exact-add accepts a complete modded Item instance");
            int craftedItemSlot = craftedInventory.FindInventorySlot(ItemID.Mushroom);
            Require(craftedItemSlot >= 0,
                "Stage 6 exact-add places the modded item in the agent inventory");
            AgentItemStack storedCraftStack = craftedInventory.GetInventorySlot(craftedItemSlot);
            Item storedCraftOutput = storedCraftStack.CreateItem();
            AgentRuntimeTestGlobalItem storedGlobal = null;
            if (storedCraftOutput != null && !storedCraftOutput.IsAir)
                storedCraftOutput.TryGetGlobalItem(out storedGlobal);

            Require(storedCraftOutput != null && storedCraftOutput.stack == 2 &&
                storedGlobal != null && storedGlobal.PersistenceMarker == 2468,
                "Stage 6 exact-add retains post-hook GlobalItem data");

            var legacy = new TagCompound
            {
                ["schemaVersion"] = 4,
                ["inventory"] = new List<int> { 0, ItemID.Mushroom, 5, 0 }
            };
            var legacyCharacter = new AgentCharacter();
            legacyCharacter.Load(legacy);
            Require(legacyCharacter.CountItem(ItemID.Mushroom) == 5 &&
                legacyCharacter.GetInventorySlot(0).ItemData == null,
                "Stage 6 keeps schema v4 scalar inventory saves compatible");

            var damagedItemDataSave = new TagCompound
            {
                ["schemaVersion"] = 5,
                ["inventory"] = new List<int> { 0, ItemID.Mushroom, 5, 0 },
                ["inventoryItemData"] = new List<TagCompound>
                {
                    new TagCompound
                    {
                        ["slot"] = 0,
                        ["item"] = new TagCompound()
                    }
                }
            };
            var recoveredDamagedItemData = new AgentCharacter();
            recoveredDamagedItemData.Load(damagedItemDataSave);
            Require(recoveredDamagedItemData.CountItem(ItemID.Mushroom) == 5 &&
                recoveredDamagedItemData.GetInventorySlot(0).ItemData == null,
                "Stage 6 falls back to compact item identity when a saved ItemIO payload is damaged");

            var saveFailureSource = new AgentCharacter();
            var saveFailureItem = new Item(ItemID.Mushroom, 3);
            saveFailureItem.GetGlobalItem<AgentRuntimeTestGlobalItem>().PersistenceMarker = 1357;
            Require(saveFailureSource.SetInventorySlot(0, saveFailureItem),
                "Stage 6 prepares a non-combat item for save-hook failure validation");

            TagCompound fallbackSave = null;
            bool fallbackSaveCompleted = false;
            AgentRuntimeTestGlobalItem.ThrowOnSaveForTest = true;
            try
            {
                fallbackSave = saveFailureSource.Save();
                fallbackSaveCompleted = true;
            }
            catch
            {
                // The assertion below reports an unexpected save failure.
            }
            finally
            {
                AgentRuntimeTestGlobalItem.ThrowOnSaveForTest = false;
            }

            bool compactFallbackPresent = false;
            bool itemDataExtensionEmpty = false;
            if (fallbackSave != null)
            {
                IList<int> compactInventory = fallbackSave.GetList<int>("inventory");
                compactFallbackPresent = compactInventory.Count >= 4 &&
                    compactInventory[0] == 0 &&
                    compactInventory[1] == ItemID.Mushroom &&
                    compactInventory[2] == 3;
                itemDataExtensionEmpty =
                    fallbackSave.GetList<TagCompound>("inventoryItemData").Count == 0;
            }

            Require(fallbackSaveCompleted && compactFallbackPresent && itemDataExtensionEmpty,
                "Stage 6 keeps compact inventory saves working when a mod GlobalItem SaveData hook fails");
        }


        private static void TestStage6CraftingAndEquipment()
        {
            TestStage6NonCombatItemDataPersistence();

            if (!TerrariaKnowledgeCatalog.IsBuilt)
                TerrariaKnowledgeCatalog.Build();

            var capacityCharacter = new AgentCharacter("Stage 6 capacity fixture");
            for (int slot = 0; slot < AgentCharacter.InventorySlotCount; slot++)
                capacityCharacter.SetInventorySlot(
                    slot, ItemID.DirtBlock, AgentCharacter.MaximumStack);
            capacityCharacter.SetInventorySlot(
                0, ItemID.Wood, AgentCharacter.MaximumStack - 1);

            Require(capacityCharacter.CanAcceptItem(ItemID.Wood, 1),
                "Stage 6 recognizes remaining capacity in a matching stack");
            Require(!capacityCharacter.CanAcceptItem(ItemID.Wood, 2),
                "Stage 6 does not overstate capacity in a nearly full matching stack");

            int resourcesBeforeRejectedAdd = capacityCharacter.ResourcesCollected;
            Require(!capacityCharacter.TryAddItemExact(ItemID.Wood, 2),
                "Stage 6 exact inventory add rejects a partial fit");
            Require(capacityCharacter.CountItem(ItemID.Wood) == AgentCharacter.MaximumStack - 1 &&
                capacityCharacter.ResourcesCollected == resourcesBeforeRejectedAdd,
                "Stage 6 rejected exact add leaves inventory and counters unchanged");

            Require(capacityCharacter.TryAddItemExact(ItemID.Wood, 1) &&
                capacityCharacter.CountItem(ItemID.Wood) == AgentCharacter.MaximumStack,
                "Stage 6 exact inventory add commits a fully fitting stack");

            capacityCharacter.SetInventorySlot(
                0, ItemID.Wood, AgentCharacter.MaximumStack - 1);
            capacityCharacter.SetInventorySlot(
                AgentCharacter.InventorySlotCount - 1, ItemID.None, 0);
            Require(capacityCharacter.CanAcceptItem(ItemID.Wood, AgentCharacter.MaximumStack + 1) &&
                !capacityCharacter.CanAcceptItem(ItemID.Wood, AgentCharacter.MaximumStack + 2),
                "Stage 6 capacity combines matching-stack space and empty-slot space");
            Require(capacityCharacter.TryAddItemExact(
                    ItemID.Wood, AgentCharacter.MaximumStack + 1) &&
                capacityCharacter.CountItem(ItemID.Wood) == AgentCharacter.MaximumStack * 2,
                "Stage 6 exact add spans a compatible stack and an empty slot");

            var nonStackableInventory = new AgentCharacter("Stage 6 item-specific stack fixture");
            for (int slot = 0; slot < AgentCharacter.InventorySlotCount - 1; slot++)
                nonStackableInventory.SetInventorySlot(
                    slot, ItemID.DirtBlock, AgentCharacter.MaximumStack);
            Item ironHelmetSample = ContentSamples.ItemsByType[ItemID.IronHelmet];
            Require(ironHelmetSample != null && ironHelmetSample.maxStack == 1,
                "Stage 6 resolves the native maxStack for non-stackable armor");
            Require(!nonStackableInventory.CanAcceptItem(ItemID.IronHelmet, 2) &&
                nonStackableInventory.CanAcceptItem(ItemID.IronHelmet, 1),
                "Stage 6 uses a one-item capacity for non-stackable armor");
            Require(nonStackableInventory.TryAddItemExact(ItemID.IronHelmet, 1) &&
                nonStackableInventory.CountItem(ItemID.IronHelmet) == 1 &&
                !nonStackableInventory.CanAcceptItem(ItemID.IronHelmet, 1),
                "Stage 6 stores non-stackable armor in its own inventory slot");

            var clampedEquipment = new AgentCharacter("Stage 6 equipment stack clamp fixture");
            clampedEquipment.SetInventorySlot(0, ItemID.IronHelmet, 2);
            clampedEquipment.SetEquipmentSlot(0, ItemID.IronHelmet, 2);
            Require(clampedEquipment.GetInventorySlot(0).Stack == 1 &&
                clampedEquipment.GetEquipmentSlot(0).Stack == 1,
                "Stage 6 clamps inventory and equipment slots to item-specific maxStack");

            var fullInventory = new AgentCharacter("Stage 6 full inventory fixture");
            fullInventory.SetInventorySlot(0, ItemID.Wood, 30);
            for (int slot = 1; slot < AgentCharacter.InventorySlotCount; slot++)
                fullInventory.SetInventorySlot(
                    slot, ItemID.DirtBlock, AgentCharacter.MaximumStack);

            int woodBeforeBlockedCraft = fullInventory.CountItem(ItemID.Wood);
            AgentCraftResult blockedCraft = AgentCraftingSystem.TryCraftDependencyStep(
                fullInventory, ItemID.WorkBench, Main.spawnTileX, Main.spawnTileY);
            Require(blockedCraft.Kind == AgentCraftResultKind.InventoryFull &&
                fullInventory.CountItem(ItemID.Wood) == woodBeforeBlockedCraft &&
                fullInventory.CountItem(ItemID.WorkBench) == 0 &&
                fullInventory.ItemsCrafted == 0,
                "Stage 6 refuses an output that cannot fit without consuming ingredients");

            var craftingCharacter = new AgentCharacter();
            craftingCharacter.SetInventorySlot(0, ItemID.Wood, 30);
            AgentCraftResult craftedWorkbench = AgentCraftingSystem.TryCraftDependencyStep(
                craftingCharacter, ItemID.WorkBench, Main.spawnTileX, Main.spawnTileY);
            if (craftedWorkbench.Kind != AgentCraftResultKind.Crafted)
            {
                IReadOnlyList<RecipeKnowledge> workbenchRecipes =
                    TerrariaKnowledgeCatalog.GetRecipesForOutput(ItemID.WorkBench);
                var recipeInfo = new System.Text.StringBuilder();
                foreach (RecipeKnowledge info in workbenchRecipes)
                {
                    if (info == null || info.RecipeIndex < 0 || info.RecipeIndex >= Recipe.numRecipes)
                        continue;
                    Recipe liveRecipe = Main.recipe[info.RecipeIndex];
                    recipeInfo.Append(" recipe#").Append(info.RecipeIndex)
                        .Append(" available=").Append(liveRecipe != null && RecipeLoader.RecipeAvailable(liveRecipe))
                        .Append(" requiredTiles=").Append(string.Join(",", info.RequiredTileTypes ?? Array.Empty<int>()));
                }
                Console.WriteLine("ORIAAI_GAMETEST_INFO: Stage 6 WorkBench craft result=" +
                    craftedWorkbench.Kind + " summary=" + (craftedWorkbench.Summary ?? "none") +
                    " wood=" + craftingCharacter.CountItem(ItemID.Wood) +
                    " recipes=" + workbenchRecipes.Count + recipeInfo);
            }
            Require(craftedWorkbench.Kind == AgentCraftResultKind.Crafted &&
                craftedWorkbench.CraftedItemType == ItemID.WorkBench &&
                craftedWorkbench.CraftedStack > 0 &&
                craftingCharacter.CountItem(ItemID.Wood) < 30 &&
                craftingCharacter.CountItem(ItemID.WorkBench) == craftedWorkbench.CraftedStack &&
                craftingCharacter.ItemsCrafted > 0,
                "Stage 6 crafts a vanilla workbench from the agent's personal materials: " +
                    craftedWorkbench.Kind + " — " + (craftedWorkbench.Summary ?? "no summary"));

            var multiBatchCharacter = new AgentCharacter();
            multiBatchCharacter.SetInventorySlot(0, ItemID.Wood, 20);
            AgentCraftResult multiBatchResult = AgentCraftingSystem.TryCraftDependencyStep(
                multiBatchCharacter, ItemID.WorkBench, 2, Main.spawnTileX, Main.spawnTileY);
            Require(multiBatchResult.Kind == AgentCraftResultKind.Crafted &&
                multiBatchCharacter.CountItem(ItemID.WorkBench) == 2 &&
                multiBatchCharacter.CountItem(ItemID.Wood) == 0 &&
                multiBatchCharacter.ItemsCrafted == 2,
                "Stage 6 reserves and consumes ingredients for every requested craft batch");

            var insufficientBatchCharacter = new AgentCharacter();
            insufficientBatchCharacter.SetInventorySlot(0, ItemID.Wood, 15);
            AgentCraftResult insufficientBatchResult = AgentCraftingSystem.TryCraftDependencyStep(
                insufficientBatchCharacter, ItemID.WorkBench, 2, Main.spawnTileX, Main.spawnTileY);
            Require(insufficientBatchResult.Kind == AgentCraftResultKind.MissingMaterials &&
                insufficientBatchResult.MissingItemType == ItemID.Wood &&
                insufficientBatchResult.MissingAmount == 5 &&
                insufficientBatchCharacter.CountItem(ItemID.Wood) == 15 &&
                insufficientBatchCharacter.CountItem(ItemID.WorkBench) == 0,
                "Stage 6 reports the full multi-batch ingredient deficit without spending partial materials");

            var armorPlannerCharacter = new AgentCharacter();
            armorPlannerCharacter.SetEquipmentSlot(0, ItemID.CopperHelmet, 1);
            AgentGoalPlan armorUpgradePlan = AgentGoalPlanner.CreatePlan(
                armorPlannerCharacter, Main.spawnTileX, Main.spawnTileY, _avatar);
            Require(armorUpgradePlan != null &&
                (armorUpgradePlan.Goal == AgentGoalType.GatherResource ||
                 armorUpgradePlan.Goal == AgentGoalType.CraftUpgrade) &&
                armorUpgradePlan.GoalItemType > ItemID.None &&
                (armorUpgradePlan.Goal != AgentGoalType.GatherResource ||
                 armorUpgradePlan.GatherAmount > 0) &&
                armorUpgradePlan.Summary != null &&
                armorUpgradePlan.Summary.StartsWith("Armor upgrade:", StringComparison.Ordinal),
                "Stage 6 plans materials or crafting for a craftable armor upgrade before continuing pickaxe progression");

            TestStage6ArmorSetRecognition();
            TestStage6AccessoryCombatSynergy();
            TestStage6UtilityAccessorySynergy();
            TestStage6AccessoryCompatibility();
            TestStage6AlternativeRecipeAndConditionParity();

            var initialToolCharacter = new AgentCharacter("Stage 6 live tool progression fixture");
            int initialToolType = AgentGoalPlanner.SelectNextPickaxe(initialToolCharacter);
            Item initialTool = initialToolType > ItemID.None &&
                initialToolType < ItemLoader.ItemCount
                ? ContentSamples.ItemsByType[initialToolType]
                : null;
            bool initialToolRecipeAvailable = false;
            if (initialToolType > ItemID.None)
            {
                foreach (RecipeKnowledge knowledge in TerrariaKnowledgeCatalog.GetRecipesForOutput(initialToolType))
                {
                    if (knowledge == null || knowledge.RecipeIndex < 0 ||
                        knowledge.RecipeIndex >= Recipe.numRecipes)
                        continue;
                    if (AgentCraftingSystem.IsRecipeAvailable(Main.recipe[knowledge.RecipeIndex]))
                    {
                        initialToolRecipeAvailable = true;
                        break;
                    }
                }
            }
            Require(initialTool != null && initialTool.pick > 0 && initialToolRecipeAvailable,
                "Stage 6 selects the first reachable mining-tool upgrade from live available recipes");

            initialToolCharacter.SetInventorySlot(0, initialToolType, 1);
            int nextToolType = AgentGoalPlanner.SelectNextPickaxe(initialToolCharacter);
            Item nextTool = nextToolType > ItemID.None && nextToolType < ItemLoader.ItemCount
                ? ContentSamples.ItemsByType[nextToolType]
                : null;
            Require(nextTool != null && nextTool.pick > initialTool.pick,
                "Stage 6 advances to the next stronger reachable mining tool rather than repeating the owned tier");

            var accessoryPlannerCharacter = new AgentCharacter();
            AgentGoalPlan accessoryUpgradePlan = AgentGoalPlanner.CreateAccessoryUpgradePlan(
                accessoryPlannerCharacter, Main.spawnTileX, Main.spawnTileY, _avatar);
            Item accessoryUpgradeSample = accessoryUpgradePlan == null ||
                accessoryUpgradePlan.GoalItemType <= ItemID.None ||
                accessoryUpgradePlan.GoalItemType >= ItemLoader.ItemCount
                ? null
                : ContentSamples.ItemsByType[accessoryUpgradePlan.GoalItemType];
            Require(accessoryUpgradePlan != null &&
                (accessoryUpgradePlan.Goal == AgentGoalType.GatherResource ||
                 accessoryUpgradePlan.Goal == AgentGoalType.CraftUpgrade) &&
                accessoryUpgradeSample != null && accessoryUpgradeSample.accessory &&
                accessoryUpgradePlan.Summary != null &&
                accessoryUpgradePlan.Summary.StartsWith("Accessory upgrade:", StringComparison.Ordinal),
                "Stage 6 plans gathering/crafting for a live-recipe accessory upgrade");

            var equipmentCharacter = new AgentCharacter("Stage 6 equipment fixture");
            Item copperHelmet = ContentSamples.ItemsByType[ItemID.CopperHelmet];
            Item ironHelmet = ContentSamples.ItemsByType[ItemID.IronHelmet];
            Require(copperHelmet != null && ironHelmet != null &&
                ironHelmet.defense > copperHelmet.defense,
                "Stage 6 resolves stronger vanilla armor samples");
            if (copperHelmet != null && ironHelmet != null &&
                ironHelmet.defense > copperHelmet.defense)
            {
                equipmentCharacter.SetInventorySlot(0, ItemID.CopperHelmet, 1);
                equipmentCharacter.SetInventorySlot(1, ItemID.IronHelmet, 1);
                int equippedChanges = equipmentCharacter.TryAutoEquipBest();
                Require(equippedChanges > 0 &&
                    equipmentCharacter.GetEquipmentSlot(0).ItemType == ItemID.IronHelmet &&
                    equipmentCharacter.GetInventorySlot(0).ItemType == ItemID.CopperHelmet,
                    "Stage 6 equips the stronger armor piece and returns the weaker piece to inventory");

                Require(equipmentCharacter.TryAutoEquipBest() == 0 &&
                    equipmentCharacter.GetEquipmentSlot(0).ItemType == ItemID.IronHelmet,
                    "Stage 6 does not replace an equipped upgrade with weaker armor");
            }

            Item musketSample = ContentSamples.ItemsByType[ItemID.Musket];
            Item musketBallSample = ContentSamples.ItemsByType[ItemID.MusketBall];
            Item copperSwordSample = ContentSamples.ItemsByType[ItemID.CopperShortsword];
            Item ironBroadswordSample = ContentSamples.ItemsByType[ItemID.IronBroadsword];
            Require(musketSample != null && musketSample.useAmmo > 0 &&
                musketBallSample != null && musketBallSample.ammo == musketSample.useAmmo &&
                copperSwordSample != null,
                "Stage 6 resolves a vanilla ammo weapon and its compatible ammunition");

            Require(copperSwordSample.DamageType == DamageClass.MeleeNoSpeed &&
                AgentCharacter.GetCombatClassForWeapon(copperSwordSample) == AgentCombatClass.Melee &&
                ironBroadswordSample != null &&
                ironBroadswordSample.DamageType == DamageClass.Melee &&
                AgentCharacter.GetCombatClassForWeapon(ironBroadswordSample) == AgentCombatClass.Melee &&
                AgentCharacter.GetCombatClassForWeapon(musketSample) == AgentCombatClass.Ranged,
                "Stage 6 classifies MeleeNoSpeed shortswords, standard melee weapons and ranged weapons correctly");

            var classAffinityCharacter = new AgentCharacter();
            classAffinityCharacter.SetEquipmentSlot(10, ItemID.CopperShortsword, 1);
            long meleeAffinityScore = AgentCharacter.GetWeaponLoadoutScoreForItem(
                ItemID.CopperShortsword, AgentCombatClass.Melee);
            long rangedAffinityScore = AgentCharacter.GetWeaponLoadoutScoreForItem(
                ItemID.CopperShortsword, AgentCombatClass.Ranged);
            Require(classAffinityCharacter.PreferredCombatClass == AgentCombatClass.Melee &&
                meleeAffinityScore > rangedAffinityScore &&
                classAffinityCharacter.GetWeaponLoadoutScore(ItemID.CopperShortsword) == meleeAffinityScore,
                "Stage 6 derives combat specialization from the usable equipped weapon and rewards matching-class weapons");

            var weaponCharacter = new AgentCharacter();
            weaponCharacter.Mana = 100;
            weaponCharacter.SetInventorySlot(0, ItemID.CopperShortsword, 1);
            weaponCharacter.SetInventorySlot(1, ItemID.Musket, 1);
            Require(weaponCharacter.GetBestWeaponItemType(preferRanged: true) ==
                ItemID.CopperShortsword,
                "Stage 6 does not select a ranged weapon while its required ammunition is missing");

            weaponCharacter.TryAddItem(ItemID.MusketBall, 30);
            Require(weaponCharacter.GetBestWeaponItemType(preferRanged: true) == ItemID.Musket &&
                weaponCharacter.PreferredCombatClass == AgentCombatClass.Ranged,
                "Stage 6 selects and infers the class of a usable ranged weapon when compatible ammunition is available");

            var weaponEquipCharacter = new AgentCharacter();
            weaponEquipCharacter.Mana = 100;
            weaponEquipCharacter.SetInventorySlot(0, ItemID.CopperShortsword, 1);
            weaponEquipCharacter.SetInventorySlot(1, ItemID.Musket, 1);
            int initialWeaponEquip = weaponEquipCharacter.TryAutoEquipBest();
            Require(initialWeaponEquip > 0 &&
                weaponEquipCharacter.GetEquipmentSlot(10).ItemType == ItemID.CopperShortsword &&
                weaponEquipCharacter.FindInventorySlot(ItemID.Musket) >= 0,
                "Stage 6 keeps an ammo-dependent weapon in inventory until ammunition is available");

            weaponEquipCharacter.TryAddItem(ItemID.MusketBall, 30);
            int rangedUpgradeEquip = weaponEquipCharacter.TryAutoEquipBest();
            Require(rangedUpgradeEquip > 0 &&
                weaponEquipCharacter.GetEquipmentSlot(10).ItemType == ItemID.Musket,
                "Stage 6 equips a stronger ranged weapon after its ammunition is acquired");

            Item diamondStaffSample = ContentSamples.ItemsByType[ItemID.DiamondStaff];
            Require(diamondStaffSample != null && diamondStaffSample.mana > 0,
                "Stage 6 resolves a vanilla mana weapon");

            var manaWeaponCharacter = new AgentCharacter();
            manaWeaponCharacter.Mana = 0;
            manaWeaponCharacter.SetInventorySlot(0, ItemID.CopperShortsword, 1);
            manaWeaponCharacter.SetInventorySlot(1, ItemID.DiamondStaff, 1);
            Require(manaWeaponCharacter.GetBestWeaponItemType(preferRanged: true) ==
                ItemID.CopperShortsword,
                "Stage 6 does not select a mana weapon when the agent has insufficient mana");

            manaWeaponCharacter.Mana = diamondStaffSample == null ? 0 : diamondStaffSample.mana;
            Require(manaWeaponCharacter.GetBestWeaponItemType(preferRanged: true) ==
                ItemID.DiamondStaff &&
                manaWeaponCharacter.PreferredCombatClass == AgentCombatClass.Magic,
                "Stage 6 selects and infers the class of a mana weapon when sufficient personal mana is available");
        }

        private static void TestStage6ArmorSetRecognition()
        {
            AgentRuntimeTestGlobalItem.EnableArmorSetBonusTest = true;
            try
            {
                var setCharacter = new AgentCharacter("Stage 6 registered armor-set fixture");
                setCharacter.SetEquipmentSlot(0, ItemID.WoodHelmet, 1);
                setCharacter.SetEquipmentSlot(1, ItemID.WoodBreastplate, 1);
                setCharacter.SetEquipmentSlot(2, ItemID.WoodGreaves, 1);

                Require(AgentCharacter.ValidateVanillaArmorSetCatalog(out string armorCatalogSummary),
                "Stage 6 validates every registered vanilla armor-set variant against live item slots: " +
                    armorCatalogSummary);

            Require(AgentCharacter.HasCompleteArmorSetBonus(
                        ItemID.WoodHelmet, ItemID.CopperChainmail, ItemID.WoodGreaves),
                    "Stage 6 recognizes a non-vanilla combination through the GlobalItem armor-set hook");

                Require(AgentCharacter.HasCompleteArmorSetBonus(
                        ItemID.AshWoodHelmet, ItemID.AshWoodBreastplate, ItemID.AshWoodGreaves),
                    "Stage 6 recognizes the vanilla Ash Wood armor family");

                Require(AgentCharacter.HasCompleteArmorSetBonus(
                        ItemID.AncientShadowHelmet, ItemID.ShadowScalemail, ItemID.AncientShadowGreaves),
                    "Stage 6 recognizes mixed Ancient and standard Shadow pieces");

                Require(AgentCharacter.HasCompleteArmorSetBonus(
                        ItemID.EskimoHood, ItemID.PinkEskimoCoat, ItemID.EskimoPants),
                    "Stage 6 recognizes mixed Snow and Pink Snow pieces");

                Require(!AgentCharacter.HasCompleteArmorSetBonus(
                        ItemID.ApprenticeHat, ItemID.ApprenticeAltShirt, ItemID.ApprenticeTrousers),
                    "Stage 6 does not mix base and upgraded Old One's Army armor tiers");

                var assemblingCharacter = new AgentCharacter("Stage 6 partial armor set fixture");
                assemblingCharacter.SetEquipmentSlot(0, ItemID.WoodHelmet, 1);
                assemblingCharacter.SetInventorySlot(0, ItemID.WoodGreaves, 1);
                long partialPotential = assemblingCharacter.GetArmorSetAssemblyPotentialScore(
                    1, ItemID.WoodBreastplate, out int piecesAfterCandidate);
                Require(partialPotential > 0 && piecesAfterCandidate == 3,
                    "Stage 6 values the final owned piece of a partially assembled vanilla armor set");

                var alreadyCompletedCharacter = new AgentCharacter("Stage 6 completed armor set fixture");
                alreadyCompletedCharacter.SetEquipmentSlot(0, ItemID.WoodHelmet, 1);
                alreadyCompletedCharacter.SetEquipmentSlot(2, ItemID.WoodGreaves, 1);
                Require(alreadyCompletedCharacter.GetArmorSetAssemblyPotentialScore(
                        1, ItemID.WoodBreastplate, out _) == 0,
                    "Stage 6 does not double-count a full-set bonus already present in the build score");

                long brokenSetUpgrade = setCharacter.GetArmorBuildUpgradeScore(
                    0, ItemID.CopperHelmet);
                long localHelmetUpgrade = AgentCharacter.GetEquipmentScoreForSlot(
                    ItemID.CopperHelmet, 0) -
                    AgentCharacter.GetEquipmentScoreForSlot(ItemID.WoodHelmet, 0);
                Require(localHelmetUpgrade >= 0 &&
                    brokenSetUpgrade < localHelmetUpgrade &&
                    brokenSetUpgrade < 0,
                    "Stage 6 includes the complete set-preservation penalty in a head-slot replacement score");

                setCharacter.SetInventorySlot(0, ItemID.CopperHelmet, 1);
                long scoreBefore = setCharacter.GetArmorBuildUpgradeScore(0, ItemID.CopperHelmet);
                int changes = setCharacter.TryAutoEquipBest();
                long scoreAfter = setCharacter.GetArmorBuildUpgradeScore(0, ItemID.CopperHelmet);
                int equippedHead = setCharacter.GetEquipmentSlot(0).ItemType;
                Require(equippedHead == ItemID.WoodHelmet,
                    "Stage 6 preserves a complete defensive armor set during auto-equipment: " +
                    "changes=" + changes + ", head=" + equippedHead +
                    ", expectedWoodHead=" + ItemID.WoodHelmet +
                    ", buildUpgradeBefore=" + scoreBefore + ", buildUpgradeAfter=" + scoreAfter);
            }
            finally
            {
                AgentRuntimeTestGlobalItem.EnableArmorSetBonusTest = false;
            }
        }

        private static void TestStage6AccessoryCombatSynergy()
        {
            Item warrior = ContentSamples.ItemsByType[ItemID.WarriorEmblem];
            Item ranger = ContentSamples.ItemsByType[ItemID.RangerEmblem];
            Item sorcerer = ContentSamples.ItemsByType[ItemID.SorcererEmblem];
            Item summoner = ContentSamples.ItemsByType[ItemID.SummonerEmblem];

            Require(warrior != null && ranger != null && sorcerer != null && summoner != null &&
                warrior.accessory && ranger.accessory && sorcerer.accessory && summoner.accessory,
                "Stage 6 resolves the vanilla melee, ranged, magic and summon emblems");

            Require(AgentCharacter.GetCombatClassForAccessory(warrior) == AgentCombatClass.Melee &&
                AgentCharacter.GetCombatClassForAccessory(ranger) == AgentCombatClass.Ranged &&
                AgentCharacter.GetCombatClassForAccessory(sorcerer) == AgentCombatClass.Magic &&
                AgentCharacter.GetCombatClassForAccessory(summoner) == AgentCombatClass.Summon,
                "Stage 6 maps class-specific accessories to the four vanilla combat specializations");

            long meleeMatch = AgentCharacter.GetAccessoryLoadoutScoreForItem(
                ItemID.WarriorEmblem, AgentCombatClass.Melee);
            long meleeMismatch = AgentCharacter.GetAccessoryLoadoutScoreForItem(
                ItemID.WarriorEmblem, AgentCombatClass.Ranged);
            Require(meleeMatch > meleeMismatch,
                "Stage 6 scores a class-aligned accessory above the same accessory on an off-class build");

            var meleeBuild = new AgentCharacter("Stage 6 melee accessory synergy fixture");
            meleeBuild.SetEquipmentSlot(10, ItemID.CopperShortsword, 1);
            meleeBuild.SetInventorySlot(0, ItemID.RangerEmblem, 1);
            meleeBuild.SetInventorySlot(1, ItemID.WarriorEmblem, 1);
            int changes = meleeBuild.TryAutoEquipBest(_avatar);
            Require(meleeBuild.PreferredCombatClass == AgentCombatClass.Melee &&
                changes >= 1 &&
                meleeBuild.GetEquipmentSlot(3).ItemType == ItemID.WarriorEmblem,
                "Stage 6 auto-equipment selects the melee-aligned emblem before an off-class alternative");

            Item moddedAccessory = new Item(ItemID.WarriorEmblem);
            moddedAccessory.DamageType = DamageClass.Ranged;
            Require(AgentCharacter.GetCombatClassForAccessory(moddedAccessory) == AgentCombatClass.Ranged,
                "Stage 6 honors an item's declared DamageType when assigning accessory affinity");
        }

        private static void TestStage6UtilityAccessorySynergy()
        {
            Item wings = ContentSamples.ItemsByType[ItemID.AngelWings];
            Item boots = ContentSamples.ItemsByType[ItemID.HermesBoots];
            Require(wings != null && wings.accessory && wings.wingSlot > 0 &&
                boots != null && boots.accessory,
                "Stage 6 resolves vanilla movement accessories for utility synergy");

            var standalone = new AgentCharacter("Stage 6 standalone wings fixture");
            long standaloneWingUpgrade =
                standalone.GetAccessoryLoadoutUpgradeScore(ItemID.AngelWings, 3);

            var movementBuild = new AgentCharacter("Stage 6 movement synergy fixture");
            movementBuild.SetEquipmentSlot(3, ItemID.HermesBoots, 1);
            long combinedWingUpgrade =
                movementBuild.GetAccessoryLoadoutUpgradeScore(ItemID.AngelWings, 4);

            Require(combinedWingUpgrade > standaloneWingUpgrade,
                "Stage 6 values wings more highly when combined with running boots");

            Require(AgentCharacter.ValidateVanillaUtilityAccessoryCatalog(out string utilityCatalogSummary),
                "Stage 6 validates movement and survival accessory profiles against live content: " +
                    utilityCatalogSummary);

            var jumpBuild = new AgentCharacter("Stage 6 jump and flight synergy fixture");
            jumpBuild.SetEquipmentSlot(3, ItemID.FrogLeg, 1);
            long wingsWithJumpUpgrade =
                jumpBuild.GetAccessoryLoadoutUpgradeScore(ItemID.AngelWings, 4);
            Require(wingsWithJumpUpgrade > standaloneWingUpgrade,
                "Stage 6 values jump support paired with wings");

            var protectionBuild = new AgentCharacter("Stage 6 protection and immunity synergy fixture");
            protectionBuild.SetEquipmentSlot(3, ItemID.WormScarf, 1);
            long standaloneImmunityUpgrade =
                protectionBuild.GetAccessoryLoadoutUpgradeScore(ItemID.AnkhCharm, 4);

            var protectionAndRegenBuild = new AgentCharacter("Stage 6 protection regeneration synergy fixture");
            protectionAndRegenBuild.SetEquipmentSlot(3, ItemID.WormScarf, 1);
            protectionAndRegenBuild.SetEquipmentSlot(4, ItemID.BandofRegeneration, 1);
            long combinedImmunityUpgrade =
                protectionAndRegenBuild.GetAccessoryLoadoutUpgradeScore(ItemID.AnkhCharm, 5);
            Require(combinedImmunityUpgrade > standaloneImmunityUpgrade,
                "Stage 6 values complementary protection, regeneration and immunity accessories");

            var environmentalBuild = new AgentCharacter("Stage 6 environmental movement synergy fixture");
            environmentalBuild.SetEquipmentSlot(3, ItemID.ArcticDivingGear, 1);
            long bootsWithEnvironmentalUpgrade =
                environmentalBuild.GetAccessoryLoadoutUpgradeScore(ItemID.TerrasparkBoots, 4);
            long standaloneBootUpgrade =
                new AgentCharacter("Stage 6 standalone boots fixture")
                    .GetAccessoryLoadoutUpgradeScore(ItemID.TerrasparkBoots, 3);
            Require(bootsWithEnvironmentalUpgrade > standaloneBootUpgrade,
                "Stage 6 values environmental protection paired with all-terrain mobility");
        }

        private static void TestStage6AccessoryCompatibility()
        {
            var slotRejectedCharacter = new AgentCharacter("Stage 6 accessory slot hook fixture");
            slotRejectedCharacter.SetInventorySlot(0, ItemID.LuckyHorseshoe, 1);
            AgentRuntimeTestGlobalItem.RejectAccessorySlotItemType = ItemID.LuckyHorseshoe;
            try
            {
                Item accessoryProbe = new Item(ItemID.LuckyHorseshoe);
                bool hasTestGlobal = accessoryProbe.TryGetGlobalItem(
                    out AgentRuntimeTestGlobalItem accessoryGlobal);
                bool directSlotAllowed = ItemLoader.CanEquipAccessory(
                    _avatar, accessoryProbe, 3, false);
                int changes = slotRejectedCharacter.TryAutoEquipBest(_avatar);
                bool allFunctionalSlotsEmpty = true;
                for (int slot = 3; slot <= 9; slot++)
                    allFunctionalSlotsEmpty &= slotRejectedCharacter.GetEquipmentSlot(slot).IsEmpty;

                Require(hasTestGlobal && !directSlotAllowed && allFunctionalSlotsEmpty,
                    "Stage 6 respects ModItem/GlobalItem accessory slot restrictions: " +
                    "global=" + hasTestGlobal + ", directAllowed=" + directSlotAllowed +
                    ", changes=" + changes + ", allSlotsEmpty=" + allFunctionalSlotsEmpty);
            }
            finally
            {
                AgentRuntimeTestGlobalItem.RejectAccessorySlotItemType = ItemID.None;
            }

            var pairRejectedCharacter = new AgentCharacter("Stage 6 accessory pair hook fixture");
            pairRejectedCharacter.SetInventorySlot(0, ItemID.LuckyHorseshoe, 1);
            pairRejectedCharacter.SetInventorySlot(1, ItemID.HermesBoots, 1);
            AgentRuntimeTestGlobalItem.RejectAccessoryPairFirst = ItemID.LuckyHorseshoe;
            AgentRuntimeTestGlobalItem.RejectAccessoryPairSecond = ItemID.HermesBoots;
            try
            {
                pairRejectedCharacter.TryAutoEquipBest(_avatar);
                int equippedAccessories = 0;
                for (int slot = 3; slot <= 9; slot++)
                {
                    if (!pairRejectedCharacter.GetEquipmentSlot(slot).IsEmpty)
                        equippedAccessories++;
                }

                Require(equippedAccessories == 1,
                    "Stage 6 respects bidirectional accessory-pair compatibility hooks");
            }
            finally
            {
                AgentRuntimeTestGlobalItem.RejectAccessoryPairFirst = ItemID.None;
                AgentRuntimeTestGlobalItem.RejectAccessoryPairSecond = ItemID.None;
                AgentRuntimeTestGlobalItem.RejectAccessoryPairOnlyInFirstDirection = false;
            }

            var duplicateAccessoryCharacter = new AgentCharacter("Stage 6 duplicate prefix fixture");
            duplicateAccessoryCharacter.SetEquipmentSlot(
                3, ItemID.LuckyHorseshoe, 1, (byte)PrefixID.Warding);
            Require(!duplicateAccessoryCharacter.CanEquipAccessoryInSlot(
                    null, ItemID.LuckyHorseshoe, 4),
                "Stage 6 rejects duplicate accessories even when their prefixes differ");

            var asymmetricPairCharacter = new AgentCharacter("Stage 6 asymmetric accessory pair fixture");
            asymmetricPairCharacter.SetEquipmentSlot(3, ItemID.HermesBoots, 1);
            AgentRuntimeTestGlobalItem.RejectAccessoryPairFirst = ItemID.LuckyHorseshoe;
            AgentRuntimeTestGlobalItem.RejectAccessoryPairSecond = ItemID.HermesBoots;
            AgentRuntimeTestGlobalItem.RejectAccessoryPairOnlyInFirstDirection = true;
            try
            {
                Require(!asymmetricPairCharacter.CanEquipAccessoryInSlot(
                        _avatar, ItemID.LuckyHorseshoe, 4),
                    "Stage 6 evaluates accessory-pair hooks in both directions");
            }
            finally
            {
                AgentRuntimeTestGlobalItem.RejectAccessoryPairFirst = ItemID.None;
                AgentRuntimeTestGlobalItem.RejectAccessoryPairSecond = ItemID.None;
                AgentRuntimeTestGlobalItem.RejectAccessoryPairOnlyInFirstDirection = false;
            }

            // Vanilla content does not set these optional Item flags, so exercise
            // the shared predicate with deterministic fixtures instead of assuming
            // a real vanilla drop carries a mod-oriented difficulty flag.
            Item expertOnlyFixture = new Item(ItemID.Mushroom);
            expertOnlyFixture.expertOnly = true;
            Require(!AgentCharacter.IsItemAvailableAtDifficulty(
                    expertOnlyFixture, false, false) &&
                AgentCharacter.IsItemAvailableAtDifficulty(
                    expertOnlyFixture, true, false),
                "Stage 6 applies Expert-only eligibility consistently without mutating global world state");

            Item masterOnlyFixture = new Item(ItemID.Mushroom);
            masterOnlyFixture.masterOnly = true;
            Require(!AgentCharacter.IsItemAvailableAtDifficulty(
                    masterOnlyFixture, true, false) &&
                AgentCharacter.IsItemAvailableAtDifficulty(
                    masterOnlyFixture, true, true),
                "Stage 6 applies Master-only eligibility consistently");
        }

        private static void TestStage6AlternativeRecipeAndConditionParity()
        {
            Recipe selectedRecipe = null;
            int outputType = ItemID.None;
            int alternativeIngredientType = ItemID.None;
            int baseIngredientType = ItemID.None;
            int ingredientAmount = 0;
            int ingredientIndex = -1;

            // Do not assume Work Bench (or any single recipe) uses a RecipeGroup.
            // Find the first live, non-combat output whose first available recipe
            // genuinely accepts an alternative item registered in a group.
            foreach (RecipeKnowledge knowledge in TerrariaKnowledgeCatalog.AllRecipes)
            {
                if (knowledge == null || knowledge.RecipeIndex < 0 ||
                    knowledge.RecipeIndex >= Recipe.numRecipes)
                    continue;

                Recipe recipe = Main.recipe[knowledge.RecipeIndex];
                if (!AgentCraftingSystem.IsRecipeAvailable(recipe) ||
                    recipe.createItem == null || recipe.createItem.IsAir ||
                    recipe.createItem.damage > 0 || recipe.createItem.accessory ||
                    recipe.createItem.ammo > 0 || recipe.createItem.useAmmo > 0)
                    continue;

                IReadOnlyList<RecipeKnowledge> outputRecipes =
                    TerrariaKnowledgeCatalog.GetRecipesForOutput(recipe.createItem.type);
                bool isFirstAvailableRecipe = true;
                foreach (RecipeKnowledge otherKnowledge in outputRecipes)
                {
                    if (otherKnowledge == null || otherKnowledge.RecipeIndex < 0 ||
                        otherKnowledge.RecipeIndex >= Recipe.numRecipes ||
                        otherKnowledge.RecipeIndex == knowledge.RecipeIndex)
                        continue;

                    Recipe other = Main.recipe[otherKnowledge.RecipeIndex];
                    if (AgentCraftingSystem.IsRecipeAvailable(other))
                    {
                        isFirstAvailableRecipe = false;
                        break;
                    }
                }

                if (!isFirstAvailableRecipe)
                    continue;

                bool outputIsAlsoIngredient = false;
                foreach (Item required in recipe.requiredItem)
                {
                    if (required != null && required.type == recipe.createItem.type)
                    {
                        outputIsAlsoIngredient = true;
                        break;
                    }
                }
                if (outputIsAlsoIngredient)
                    continue;

                for (int currentIngredientIndex = 0;
                    currentIngredientIndex < recipe.requiredItem.Count;
                    currentIngredientIndex++)
                {
                    Item ingredient = recipe.requiredItem[currentIngredientIndex];
                    if (ingredient == null || ingredient.type <= ItemID.None || ingredient.stack <= 0)
                        continue;

                    foreach (int groupId in recipe.acceptedGroups)
                    {
                        if (!RecipeGroup.recipeGroups.TryGetValue(groupId, out RecipeGroup group) ||
                            group == null || !group.ValidItems.Contains(ingredient.type))
                            continue;

                        bool groupOverlapsAnotherIngredient = false;
                        for (int otherIndex = 0; otherIndex < recipe.requiredItem.Count; otherIndex++)
                        {
                            if (otherIndex != currentIngredientIndex &&
                                recipe.requiredItem[otherIndex] != null &&
                                group.ValidItems.Contains(recipe.requiredItem[otherIndex].type))
                            {
                                groupOverlapsAnotherIngredient = true;
                                break;
                            }
                        }

                        if (groupOverlapsAnotherIngredient)
                            continue;

                        foreach (int alternative in group.ValidItems)
                        {
                            if (alternative <= ItemID.None || alternative == ingredient.type ||
                                alternative >= ItemLoader.ItemCount ||
                                !recipe.AcceptedByItemGroups(alternative, ingredient.type))
                                continue;

                            bool usedByAnotherIngredient = false;
                            for (int otherIndex = 0; otherIndex < recipe.requiredItem.Count; otherIndex++)
                            {
                                if (otherIndex != currentIngredientIndex &&
                                    recipe.requiredItem[otherIndex] != null &&
                                    recipe.requiredItem[otherIndex].type == alternative)
                                {
                                    usedByAnotherIngredient = true;
                                    break;
                                }
                            }

                            if (usedByAnotherIngredient)
                                continue;

                            selectedRecipe = recipe;
                            outputType = recipe.createItem.type;
                            alternativeIngredientType = alternative;
                            baseIngredientType = ingredient.type;
                            ingredientAmount = ingredient.stack;
                            ingredientIndex = currentIngredientIndex;
                            break;
                        }

                        if (selectedRecipe != null)
                            break;
                    }

                    if (selectedRecipe != null)
                        break;
                }

                if (selectedRecipe != null)
                    break;
            }

            Require(selectedRecipe != null && alternativeIngredientType > ItemID.None,
                "Stage 6 discovers an available non-combat recipe with a registered alternative ingredient group");
            if (selectedRecipe != null && alternativeIngredientType > ItemID.None)
            {
                var alternativeCharacter = new AgentCharacter();
                for (int i = 0; i < selectedRecipe.requiredItem.Count; i++)
                {
                    Item ingredient = selectedRecipe.requiredItem[i];
                    int type = i == ingredientIndex ? alternativeIngredientType : ingredient.type;
                    alternativeCharacter.TryAddItem(type, ingredient.stack);
                }
                // Make the alternative unambiguously preferable even when a
                // different non-group ingredient shares the base item type.
                alternativeCharacter.TryAddItem(
                    alternativeIngredientType, Math.Max(100, ingredientAmount * 100));

                int plannedMissing = AgentGoalPlanner.GetFirstMissingMaterialForItem(
                    alternativeCharacter, outputType);
                Require(plannedMissing == ItemID.None,
                    "Stage 6 progression planner resolves the same live recipe-group alternative as execution: " +
                    "missing=" + plannedMissing + ", output=" + outputType);

                int selected = AgentCraftingSystem.SelectIngredientType(
                    alternativeCharacter, selectedRecipe, baseIngredientType,
                    new Dictionary<int, int>());
                Require(selected == alternativeIngredientType,
                    "Stage 6 planner/executor share the inventory-aware recipe-group alternative selector: " +
                    "selected=" + selected + ", expected=" + alternativeIngredientType +
                    ", base=" + baseIngredientType);

                AgentCraftResult result = AgentCraftingSystem.TryCraftDependencyStep(
                    alternativeCharacter, outputType, Main.spawnTileX, Main.spawnTileY);
                Require(result.Kind == AgentCraftResultKind.Crafted ||
                    result.Kind == AgentCraftResultKind.NeedsStation,
                    "Stage 6 executor accepts a live alternative ingredient before checking station availability: " +
                    "kind=" + result.Kind + ", summary=" + (result.Summary ?? "none") +
                    ", selectedCount=" + alternativeCharacter.CountItem(selected) +
                    ", output=" + outputType);
            }

            bool sawConditionalRecipe = false;
            bool conditionsMatch = true;
            foreach (RecipeKnowledge knowledge in TerrariaKnowledgeCatalog.AllRecipes)
            {
                if (knowledge == null || knowledge.RecipeIndex < 0 ||
                    knowledge.RecipeIndex >= Recipe.numRecipes)
                    continue;

                Recipe recipe = Main.recipe[knowledge.RecipeIndex];
                if (recipe == null || recipe.Conditions == null || recipe.Conditions.Count == 0)
                    continue;

                sawConditionalRecipe = true;
                conditionsMatch &= AgentCraftingSystem.IsRecipeAvailable(recipe) ==
                    (!recipe.Disabled && RecipeLoader.RecipeAvailable(recipe));
            }

            Require(sawConditionalRecipe && conditionsMatch,
                "Stage 6 planner and executor use the same live tModLoader recipe-condition predicate");
        }

        private static void TestExtendedPlayerStateRoundTrip()
        {
            Item originalVanityHead = _avatar.armor[10] == null ? new Item() : _avatar.armor[10].Clone();
            Item originalVanityAccessory = _avatar.armor[13] == null ? new Item() : _avatar.armor[13].Clone();
            Item originalDye = _avatar.dye[0] == null ? new Item() : _avatar.dye[0].Clone();
            Item originalMiscEquip = _avatar.miscEquips[0] == null ? new Item() : _avatar.miscEquips[0].Clone();
            Item originalMiscDye = _avatar.miscDyes[0] == null ? new Item() : _avatar.miscDyes[0].Clone();
            bool originalHidden = _avatar.hideVisibleAccessory.Length > 0 && _avatar.hideVisibleAccessory[0];
            bool originalBuffImmunity = BuffID.Poisoned < _avatar.buffImmune.Length &&
                _avatar.buffImmune[BuffID.Poisoned];
            bool originalImmune = _avatar.immune;
            int originalImmuneTime = _avatar.immuneTime;
            int originalPotionDelay = _avatar.potionDelay;
            float originalManaRegenDelay = _avatar.manaRegenDelay;
            int[] originalHurtCooldowns = (int[])_avatar.hurtCooldowns.Clone();

            try
            {
                _avatar.armor[10] = new Item(ItemID.Goggles, 1);
                _avatar.armor[10].GetGlobalItem<AgentRuntimeTestGlobalItem>().PersistenceMarker = 101;
                _avatar.armor[13] = new Item(ItemID.LuckyHorseshoe, 1);
                _avatar.dye[0] = new Item(ItemID.RedDye, 1);
                _avatar.dye[0].GetGlobalItem<AgentRuntimeTestGlobalItem>().PersistenceMarker = 202;
                _avatar.miscEquips[0] = new Item(ItemID.CompanionCube, 1);
                _avatar.miscEquips[0].GetGlobalItem<AgentRuntimeTestGlobalItem>().PersistenceMarker = 303;
                _avatar.miscDyes[0] = new Item(ItemID.RedDye, 1);
                _avatar.miscDyes[0].GetGlobalItem<AgentRuntimeTestGlobalItem>().PersistenceMarker = 404;

                // The serialized custom field changes without changing any scalar
                // item identity. It must still dirty the extended Player snapshot.
                _avatar.CaptureExtendedPlayerState(refreshItemDataFingerprints: true);
                _avatar.armor[10].GetGlobalItem<AgentRuntimeTestGlobalItem>().PersistenceMarker = 111;
                Require(_avatar.CaptureExtendedPlayerState(refreshItemDataFingerprints: true),
                    "Player extended-state fingerprint detects per-item GlobalItem changes in vanity slots");
                Require(!_avatar.CaptureExtendedPlayerState(refreshItemDataFingerprints: true),
                    "Player extended-state fingerprint stays clean when cosmetic item data is unchanged");
                if (_avatar.hideVisibleAccessory.Length > 0)
                    _avatar.hideVisibleAccessory[0] = true;
                if (BuffID.Poisoned < _avatar.buffImmune.Length)
                    _avatar.buffImmune[BuffID.Poisoned] = true;
                _avatar.immune = true;
                _avatar.immuneTime = 42;
                _avatar.potionDelay = 321;
                _avatar.manaRegenDelay = 3.5f;
                if (_avatar.hurtCooldowns.Length > 0)
                    _avatar.hurtCooldowns[0] = 27;

                TagCompound saved = _avatar.SaveAgentData();
                AgentPlayerAvatar restored = new AgentPlayerAvatar();
                restored.LoadAgentData(saved);

                Require(restored.armor[10].type == ItemID.Goggles,
                    "Player vanity armor save/load");
                Require(restored.armor[13].type == ItemID.LuckyHorseshoe,
                    "Player vanity accessory save/load");
                Require(restored.dye[0].type == ItemID.RedDye,
                    "Player dye save/load");
                Require(restored.miscEquips[0].type == ItemID.CompanionCube &&
                    restored.miscDyes[0].type == ItemID.RedDye,
                    "Player misc equipment and dye save/load");

                AgentRuntimeTestGlobalItem restoredVanityGlobal;
                AgentRuntimeTestGlobalItem restoredDyeGlobal;
                AgentRuntimeTestGlobalItem restoredMiscGlobal;
                AgentRuntimeTestGlobalItem restoredMiscDyeGlobal;
                bool cosmeticSaveDataPreserved =
                    restored.armor[10].TryGetGlobalItem(out restoredVanityGlobal) &&
                    restoredVanityGlobal.PersistenceMarker == 111 &&
                    restored.dye[0].TryGetGlobalItem(out restoredDyeGlobal) &&
                    restoredDyeGlobal.PersistenceMarker == 202 &&
                    restored.miscEquips[0].TryGetGlobalItem(out restoredMiscGlobal) &&
                    restoredMiscGlobal.PersistenceMarker == 303 &&
                    restored.miscDyes[0].TryGetGlobalItem(out restoredMiscDyeGlobal) &&
                    restoredMiscDyeGlobal.PersistenceMarker == 404;
                Require(cosmeticSaveDataPreserved,
                    "Player cosmetic ModItem/GlobalItem data survives world save/load");
                Require(restored.hideVisibleAccessory.Length > 0 && restored.hideVisibleAccessory[0],
                    "Player accessory visibility save/load");
                Require(BuffID.Poisoned < restored.buffImmune.Length &&
                    restored.buffImmune[BuffID.Poisoned],
                    "Player buff immunity save/load");
                Require(restored.immune && restored.immuneTime == 42,
                    "Player temporary immunity save/load");
                Require(restored.hurtCooldowns.Length > 0 && restored.hurtCooldowns[0] == 27 &&
                    restored.potionDelay == 321 &&
                    Math.Abs(restored.manaRegenDelay - 3.5f) < 0.01f,
                    "Player hurt and potion cooldown save/load");

                TagCompound extended = saved.GetCompound("playerExtendedState");
                int savedModdedSlots = extended.GetList<TagCompound>("moddedAccessorySlots").Count;
                int actualModdedSlots = _avatar.GetModPlayer<ModAccessorySlotPlayer>().SlotCount;
                Require(savedModdedSlots == actualModdedSlots,
                    "modded accessory slots are included in Player save data");

                using (var stream = new MemoryStream())
                {
                    using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
                        _avatar.WriteAgentNetState(writer);

                    stream.Position = 0;
                    var networkRestored = new AgentPlayerAvatar();
                    using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true))
                    {
                        string rosterId = reader.ReadString();
                        networkRestored.ReadAgentNetState(reader);
                        Require(rosterId == networkRestored.Brain.Character.Id,
                            "extended Player network snapshot keeps agent identity");
                    }

                    Require(networkRestored.armor[10].type == ItemID.Goggles &&
                        networkRestored.dye[0].type == ItemID.RedDye,
                        "Player vanity and dyes synchronize over network");

                    AgentRuntimeTestGlobalItem networkVanityGlobal;
                    AgentRuntimeTestGlobalItem networkDyeGlobal;
                    AgentRuntimeTestGlobalItem networkMiscGlobal;
                    AgentRuntimeTestGlobalItem networkMiscDyeGlobal;
                    bool cosmeticNetworkDataPreserved =
                        networkRestored.armor[10].TryGetGlobalItem(out networkVanityGlobal) &&
                        networkVanityGlobal.PersistenceMarker == 111 &&
                        networkRestored.dye[0].TryGetGlobalItem(out networkDyeGlobal) &&
                        networkDyeGlobal.PersistenceMarker == 202 &&
                        networkRestored.miscEquips[0].TryGetGlobalItem(out networkMiscGlobal) &&
                        networkMiscGlobal.PersistenceMarker == 303 &&
                        networkRestored.miscDyes[0].TryGetGlobalItem(out networkMiscDyeGlobal) &&
                        networkMiscDyeGlobal.PersistenceMarker == 404;
                    Require(cosmeticNetworkDataPreserved,
                        "Player cosmetic ModItem/GlobalItem data synchronizes over network");

                    TagCompound damagedExtendedState = new TagCompound
                    {
                        ["agentName"] = "Cosmetic fallback fixture",
                        ["playerExtendedState"] = new TagCompound
                        {
                            ["vanityArmor"] = new List<TagCompound>
                            {
                                new TagCompound
                                {
                                    ["oriaAiItemType"] = ItemID.Goggles.ToString(),
                                    ["oriaAiItemStack"] = "1",
                                    ["oriaAiItemPrefix"] = "0",
                                    ["oriaAiItemData"] = new TagCompound()
                                },
                                new TagCompound
                                {
                                    ["oriaAiItemType"] = ItemID.Goggles.ToString(),
                                    ["oriaAiItemStack"] = "1",
                                    ["oriaAiItemPrefix"] = "0",
                                    ["oriaAiItemData"] = ItemIO.Save(new Item(ItemID.RedDye, 1))
                                }
                            }
                        }
                    };
                    var damagedExtendedRestored = new AgentPlayerAvatar();
                    damagedExtendedRestored.LoadAgentData(damagedExtendedState);
                    Require(damagedExtendedRestored.armor[10].type == ItemID.Goggles &&
                        damagedExtendedRestored.armor[10].stack == 1,
                        "Player extended-state load recovers a safe cosmetic slot from a damaged ItemIO payload");
                    Require(damagedExtendedRestored.armor[11].type == ItemID.Goggles,
                        "Player extended-state load rejects a valid ItemIO payload with mismatched compact identity");

                    TagCompound legacyExtendedState = new TagCompound
                    {
                        ["agentName"] = "Legacy cosmetic fixture",
                        ["playerExtendedState"] = new TagCompound
                        {
                            ["vanityArmor"] = new List<TagCompound>
                            {
                                ItemIO.Save(new Item(ItemID.Goggles, 1))
                            }
                        }
                    };
                    var legacyExtendedRestored = new AgentPlayerAvatar();
                    legacyExtendedRestored.LoadAgentData(legacyExtendedState);
                    Require(legacyExtendedRestored.armor[10].type == ItemID.Goggles,
                        "Player extended-state load remains compatible with legacy raw ItemIO slot tags");

                    bool fallbackSaveCompleted = false;
                    TagCompound fallbackSave = null;
                    AgentRuntimeTestGlobalItem.ThrowOnSaveForTest = true;
                    AgentRuntimeTestGlobalItem.ThrowOnSaveItemType = ItemID.Goggles;
                    try
                    {
                        fallbackSave = _avatar.SaveAgentData();
                        fallbackSaveCompleted = true;
                    }
                    catch
                    {
                        // The assertion below reports an unexpected full-save failure.
                    }
                    finally
                    {
                        AgentRuntimeTestGlobalItem.ThrowOnSaveForTest = false;
                        AgentRuntimeTestGlobalItem.ThrowOnSaveItemType = ItemID.None;
                    }

                    AgentPlayerAvatar fallbackRestored = null;
                    if (fallbackSave != null)
                    {
                        fallbackRestored = new AgentPlayerAvatar();
                        fallbackRestored.LoadAgentData(fallbackSave);
                    }

                    Require(fallbackSaveCompleted && fallbackRestored != null &&
                        fallbackRestored.armor[10].type == ItemID.Goggles &&
                        fallbackRestored.armor[10].stack == 1 &&
                        fallbackRestored.armor[10].GetGlobalItem<AgentRuntimeTestGlobalItem>().PersistenceMarker == 0,
                        "Player extended-state save keeps a safe cosmetic item when GlobalItem SaveData throws");

                    Require(networkRestored.immune && networkRestored.immuneTime == 42 &&
                        networkRestored.hurtCooldowns.Length > 0 &&
                        networkRestored.hurtCooldowns[0] == 27,
                        "Player immunity and cooldowns synchronize over network");
                }
            }
            finally
            {
                _avatar.armor[10] = originalVanityHead;
                _avatar.armor[13] = originalVanityAccessory;
                _avatar.dye[0] = originalDye;
                _avatar.miscEquips[0] = originalMiscEquip;
                _avatar.miscDyes[0] = originalMiscDye;
                if (_avatar.hideVisibleAccessory.Length > 0)
                    _avatar.hideVisibleAccessory[0] = originalHidden;
                if (BuffID.Poisoned < _avatar.buffImmune.Length)
                    _avatar.buffImmune[BuffID.Poisoned] = originalBuffImmunity;
                _avatar.immune = originalImmune;
                _avatar.immuneTime = originalImmuneTime;
                _avatar.potionDelay = originalPotionDelay;
                _avatar.manaRegenDelay = originalManaRegenDelay;
                Array.Copy(originalHurtCooldowns, _avatar.hurtCooldowns, originalHurtCooldowns.Length);
            }
        }

        private static void TestMountActivation()
        {
            int mountItemType = ItemID.None;
            int itemLimit = ItemLoader.ItemCount;
            for (int itemType = 1; itemType < itemLimit; itemType++)
            {
                Item sample = ContentSamples.ItemsByType[itemType];
                if (sample == null || sample.IsAir || sample.mountType < 0 ||
                    sample.mountType >= MountID.Count || MountID.Sets.Cart[sample.mountType])
                    continue;

                mountItemType = itemType;
                break;
            }

            if (mountItemType <= ItemID.None)
            {
                Require(false, "mount item catalogue");
                return;
            }

            Vector2 previousPosition = _avatar.position;
            _avatar.Brain.Character.TryAddItem(mountItemType, 1);
            _avatar.SynchronizeCharacter(_avatar.Brain.Character);
            _avatar.wet = false;
            _avatar.position = new Vector2(
                Main.spawnTileX * 16f,
                Math.Max(16f, ((float)Main.worldSurface - 20f) * 16f));

            InvokeBrain<object>("TryMountForTravel");
            Require(_avatar.mount.Active, "automatic surface mount activation");
            _avatar.position = previousPosition;
            _avatar.velocity = Vector2.Zero;
        }

        private static void TestSaveLoadRoundTrip()
        {
            TagCompound saved = _avatar.SaveAgentData();
            var restored = new AgentPlayerAvatar();
            restored.LoadAgentData(saved);

            Require(restored.Brain.Character.Id == _avatar.Brain.Character.Id,
                "personal identity save/load");
            Require(restored.Brain.Character.CountItem(ItemID.Wood) ==
                _avatar.Brain.Character.CountItem(ItemID.Wood),
                "personal inventory save/load");
            Require(restored.Brain.Character.CountItem(ItemID.SwiftnessPotion) ==
                _avatar.Brain.Character.CountItem(ItemID.SwiftnessPotion),
                "personal consumable state save/load");
            Require(Array.IndexOf(restored.buffType, BuffID.Swiftness) >= 0,
                "Player buff state save/load");
        }

        private static void TestWorldSaveCollection()
        {
            var savedWorld = new TagCompound();
            ModContent.GetInstance<AgentPlayerWorldSystem>().SaveWorldData(savedWorld);

            Require(savedWorld.ContainsKey(WorldAgentsKey), "world stores agent roster");
            if (savedWorld.ContainsKey(WorldAgentsKey))
                Require(savedWorld.GetList<TagCompound>(WorldAgentsKey).Count > 0,
                    "world roster contains registered agent");
        }

        private static T InvokeBrain<T>(string methodName, params object[] arguments)
        {
            MethodInfo method = typeof(AgentBrain).GetMethod(
                methodName, BindingFlags.Instance | BindingFlags.NonPublic);
            if (method == null)
                throw new MissingMethodException(typeof(AgentBrain).FullName, methodName);

            object value = method.Invoke(_avatar.Brain, arguments);
            if (typeof(T) == typeof(object))
                return default;

            return (T)value;
        }

        private static void Require(bool passed, string name)
        {
            if (passed)
            {
                string message = "ORIAAI_GAMETEST_PASS: " + name;
                Console.WriteLine(message);
                WriteProgress(message);
            }
            else
                Fail(name, "assertion returned false");
        }

        private static void Fail(string name, string detail)
        {
            _failures++;
            string message = "ORIAAI_GAMETEST_FAIL: " + name + " — " + detail;
            Console.WriteLine(message);
            WriteProgress(message);
        }

        private static void WriteProgress(string line)
        {
            if (string.IsNullOrWhiteSpace(_progressFilePath))
                return;

            try
            {
                File.AppendAllText(_progressFilePath, line + Environment.NewLine);
            }
            catch (Exception exception)
            {
                Console.WriteLine("ORIAAI_GAMETEST_PROGRESS_FILE_FAIL: " + exception.Message);
            }
        }

        private static void Finish()
        {
            if (_avatar != null)
                AgentPlayerWorldSystem.RemoveAgent(_avatar);

            AgentPlayerManager.SetPaused(false);
            _running = false;
            string result = _failures == 0
                ? "ORIAAI_GAMETEST_DONE: PASS"
                : "ORIAAI_GAMETEST_DONE: FAIL (" + _failures + " failures)";

            if (!string.IsNullOrWhiteSpace(_resultFilePath))
            {
                try
                {
                    File.WriteAllText(_resultFilePath, result);
                }
                catch (Exception exception)
                {
                    Console.WriteLine("ORIAAI_GAMETEST_RESULT_FILE_FAIL: " + exception.Message);
                }
            }

            Console.WriteLine(result);
            WriteProgress(result);
            _avatar = null;
        }
    }
}
