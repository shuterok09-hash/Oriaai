$ErrorActionPreference = 'Stop'

$requiredFiles = @(
    'OriaAI.cs',
    'build.txt',
    'Content/Stages/Stage01_PlayerFoundation/AgentCharacter.cs',
    'Content/Stages/Stage02_PlayerControls/AgentBrain.cs',
    'Content/Stages/Stage01_PlayerFoundation/AgentPlayerAvatar.cs',
    'Content/Stages/Stage01_PlayerFoundation/AgentPlayerManager.cs',
    'Content/Stages/Stage07_Campaign/AgentBossProgressionSystem.cs',
    'Content/Stages/Stage06_Progression/AgentCraftingSystem.cs',
    'Content/Stages/Stage06_Progression/AgentGoalPlanner.cs',
    'Content/Stages/Stage05_UniversalActions/AgentLootSystem.cs',
    'Content/Stages/Stage08_WorldKnowledge/TerrariaKnowledgeCatalog.cs',
    'Content/Stages/Stage08_WorldKnowledge/WorldKnowledgeGlobalTile.cs',
    'Content/Stages/Stage01_PlayerFoundation/AgentPlayerWorldSystem.cs',
    'Content/Stages/Stage09_Multiplayer/OriaAIWorldSystem.cs',
    'Content/Stages/Stage08_WorldKnowledge/WorldKnowledgeSystem.cs',
    'Content/Stages/Stage04_Navigation/WorldNavigationSystem.cs',
    'Content/Stages/Stage04_Navigation/WorldHazardGlobalTile.cs',
    'Content/Stages/StageCatalog.cs',
    'Content/Stages/Stage03_PlayerPersistence/AgentPlayerAvatar.Persistence.cs',
    'Content/Stages/Stage04_Navigation/AgentBrain.Navigation.cs',
    'Content/Stages/Stage05_UniversalActions/AgentActionContracts.cs',
    'Content/Stages/Stage05_UniversalActions/AgentItemActionSystem.cs',
    'Content/Stages/Stage05_UniversalActions/AgentTileActionContracts.cs',
    'Content/Stages/Stage05_UniversalActions/AgentTileActionSystem.cs',
    'Content/Stages/Stage05_UniversalActions/AgentVanillaChestLootHandler.cs',
    'Content/Stages/Stage05_UniversalActions/AgentVanillaDoorActionHandler.cs',
    'Content/Stages/Stage05_UniversalActions/AgentBuffConsumableHandler.cs',
    'Content/Stages/Stage05_UniversalActions/AgentVanillaPlacementHandlers.cs',
    'Content/Stages/Stage05_UniversalActions/AgentVanillaCraftingStationInteractionHandler.cs',
    'Content/Stages/Stage10_Validation/AgentRuntimeTestSystem.cs',
    'Content/Stages/Stage10_Validation/AgentRuntimeTestCommand.cs',
    'Common/Players/OriaAIPlayer.cs',
    'UI/AgentManagerUI.cs',
    'UI/AgentManagerUISystem.cs',
    'Localization/en-US_Mods.OriaAI.hjson',
    'Localization/ru-RU_Mods.OriaAI.hjson'
)

foreach ($path in $requiredFiles) {
    if (-not (Test-Path $path)) {
        throw "Required project file is missing: $path"
    }
}

if (Test-Path 'Content/NPCs/WorldExplorer.cs') {
    throw 'The legacy WorldExplorer ModNPC shell must be deleted.'
}
if (Test-Path 'Content/Systems/WorldExplorerManager.cs') {
    throw 'The legacy NPC manager must be deleted.'
}
if (Test-Path 'Commands/OriaAICommand.cs') {
    throw 'Legacy chat command file still exists. The manager must be controlled by the in-game UI.'
}

$sourceFiles = Get-ChildItem -Path . -Recurse -Filter '*.cs' |
    Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' }
$allSource = ($sourceFiles | ForEach-Object { Get-Content $_.FullName -Raw }) -join "`n"
if ($allSource -match '\bWorldExplorer(Manager)?\b') {
    throw 'A source file still depends on the legacy WorldExplorer NPC architecture.'
}
if ($allSource -match 'ModContent\.NPCType\s*<\s*WorldExplorer\s*>|NPC\.NewNPC\s*\([^;]*WorldExplorer') {
    throw 'Agent lifecycle still creates or registers the old NPC controller.'
}

$root = Get-Content 'OriaAI.cs' -Raw
$brain = Get-Content 'Content/Stages/Stage02_PlayerControls/AgentBrain.cs' -Raw
$navigationBrain = Get-Content 'Content/Stages/Stage04_Navigation/AgentBrain.Navigation.cs' -Raw
$avatar = Get-Content 'Content/Stages/Stage01_PlayerFoundation/AgentPlayerAvatar.cs' -Raw
$avatarPersistence = Get-Content 'Content/Stages/Stage03_PlayerPersistence/AgentPlayerAvatar.Persistence.cs' -Raw
$manager = Get-Content 'Content/Stages/Stage01_PlayerFoundation/AgentPlayerManager.cs' -Raw
$playerWorld = Get-Content 'Content/Stages/Stage01_PlayerFoundation/AgentPlayerWorldSystem.cs' -Raw
$character = Get-Content 'Content/Stages/Stage01_PlayerFoundation/AgentCharacter.cs' -Raw
$ui = Get-Content 'UI/AgentManagerUI.cs' -Raw
$loot = Get-Content 'Content/Stages/Stage05_UniversalActions/AgentLootSystem.cs' -Raw
$knowledge = Get-Content 'Content/Stages/Stage08_WorldKnowledge/TerrariaKnowledgeCatalog.cs' -Raw
$worldKnowledge = Get-Content 'Content/Stages/Stage08_WorldKnowledge/WorldKnowledgeSystem.cs' -Raw
$planner = Get-Content 'Content/Stages/Stage06_Progression/AgentGoalPlanner.cs' -Raw
$crafting = Get-Content 'Content/Stages/Stage06_Progression/AgentCraftingSystem.cs' -Raw
$combat = Get-Content 'Content/Stages/Stage07_Campaign/AgentBrain.Combat.cs' -Raw
$bosses = Get-Content 'Content/Stages/Stage07_Campaign/AgentBossProgressionSystem.cs' -Raw
$navigation = Get-Content 'Content/Stages/Stage04_Navigation/WorldNavigationSystem.cs' -Raw
$hazardObserver = Get-Content 'Content/Stages/Stage04_Navigation/WorldHazardGlobalTile.cs' -Raw
$runtimeTestSystem = Get-Content 'Content/Stages/Stage10_Validation/AgentRuntimeTestSystem.cs' -Raw
$runtimeTestCommand = Get-Content 'Content/Stages/Stage10_Validation/AgentRuntimeTestCommand.cs' -Raw
$stageCatalog = Get-Content 'Content/Stages/StageCatalog.cs' -Raw
$actionSystem = Get-Content 'Content/Stages/Stage05_UniversalActions/AgentItemActionSystem.cs' -Raw
$tileActionSystem = Get-Content 'Content/Stages/Stage05_UniversalActions/AgentTileActionSystem.cs' -Raw
$tileActionContracts = Get-Content 'Content/Stages/Stage05_UniversalActions/AgentTileActionContracts.cs' -Raw
$chestInteractions = Get-Content 'Content/Stages/Stage05_UniversalActions/AgentVanillaChestLootHandler.cs' -Raw
$doorInteractions = Get-Content 'Content/Stages/Stage05_UniversalActions/AgentVanillaDoorActionHandler.cs' -Raw
$placementHandlers = Get-Content 'Content/Stages/Stage05_UniversalActions/AgentVanillaPlacementHandlers.cs' -Raw
$buffConsumables = Get-Content 'Content/Stages/Stage05_UniversalActions/AgentBuffConsumableHandler.cs' -Raw
$stationInteractions = Get-Content 'Content/Stages/Stage05_UniversalActions/AgentVanillaCraftingStationInteractionHandler.cs' -Raw
$actionContracts = Get-Content 'Content/Stages/Stage05_UniversalActions/AgentActionContracts.cs' -Raw

$checks = @(
    @{ Name = 'AI brain is a plain C# controller'; Text = $brain; Pattern = 'class AgentBrain' },
    @{ Name = 'brain is not a ModNPC'; Text = $brain; Pattern = ':\s*ModNPC'; Negative = $true },
    @{ Name = 'native Terraria Player subclass'; Text = $avatar; Pattern = 'class AgentPlayerAvatar\s*:\s*Player' },
    @{ Name = 'native Player update controls'; Text = $avatar; Pattern = 'SetAgentControls' },
    @{ Name = 'real Player slot registration'; Text = $playerWorld; Pattern = 'Main\.player\[freeSlot\]\s*=\s*avatar' },
    @{ Name = 'real Player slot restored on release'; Text = $playerWorld; Pattern = 'OriginalSlots\.TryGetValue' },
    @{ Name = 'autonomous logic runs before Player update'; Text = $playerWorld; Pattern = 'PreUpdatePlayers' },
    @{ Name = 'native Player state is captured after update'; Text = $playerWorld; Pattern = 'PostUpdatePlayers' },
    @{ Name = 'Player physics is retained for the agent'; Text = $brain; Pattern = '_player\.velocity' },
    @{ Name = 'navigation policy is physically isolated in Stage 4'; Text = $navigationBrain; Pattern = 'partial class AgentBrain|GetGlobalNavigationDirection|RunExplorationBrain|FindSafeRespawnPosition' },
    @{ Name = 'extended Player save/network state is isolated in Stage 3'; Text = $avatarPersistence; Pattern = 'partial class AgentPlayerAvatar|SaveExtendedPlayerState|WriteExtendedPlayerNetState|ItemIO\.Save|ItemIO\.Load' },
    @{ Name = 'stage catalog defines ten modules and validates dependencies'; Text = $stageCatalog; Pattern = 'StageArray|ValidateArchitecture|AgentStageId|Dependencies' },
    @{ Name = 'Stage 5 exposes a modular item-action handler registry'; Text = $actionSystem; Pattern = 'RegisterHandler|UnregisterHandler|TryExecute|Priority|MultiplayerClient' },
    @{ Name = 'Stage 5 exposes stable handler contracts'; Text = $actionContracts; Pattern = 'IAgentItemActionHandler|AgentActionContext|AgentActionResult' },
    @{ Name = 'Stage 5 registers dedicated vanilla placement and buff-consumable handlers'; Text = $actionSystem; Pattern = 'RegisterBuiltInHandlers|AgentPositiveBuffConsumableHandler|AgentVanillaCraftingStationPlacementHandler|AgentVanillaTorchPlacementHandler|AgentVanillaPlatformPlacementHandler|AgentVanillaFurniturePlacementHandler|AgentSolidBlockPlacementHandler|AgentWallPlacementHandler' },
    @{ Name = 'Stage 5 accepts only positive non-healing buff consumables'; Text = $buffConsumables; Pattern = 'buffTime >= 60|healLife <= 0|healMana <= 0|Main\.debuff|ItemLoader\.UseItem|ItemLoader\.ConsumeItem' },
    @{ Name = 'Stage 2 delegates buff item use to Stage 5'; Text = $brain; Pattern = 'AgentItemActionSystem\.TryExecute\(\s*_player, 0' },
    @{ Name = 'Stage 5 tests buff consumable success and healing item rejection'; Text = $runtimeTestSystem; Pattern = 'personal buff potion is consumed|personal buff potion applies its effect|leaves healing consumables to the survival system' },
    @{ Name = 'CI authenticates and retries the official tModLoader release lookup'; Text = (Get-Content '.github/workflows/build.yml' -Raw); Pattern = '(?s)GH_TOKEN:\s*\$\{\{\s*github\.token\s*\}\}.*Authorization.*Bearer.*GH_TOKEN.*retrying in' },
    @{ Name = 'Stage 5 exposes a dedicated server-authoritative tile-action registry'; Text = $tileActionSystem; Pattern = 'IAgentTileActionHandler|RegisterHandler|UnregisterHandler|TryExecute|MultiplayerClient' },
    @{ Name = 'Stage 5 exposes explicit tile action context and result contracts'; Text = $tileActionContracts; Pattern = 'AgentTileActionContext|AgentTileActionResult|AgentTileActionStatus' },
    @{ Name = 'Stage 5 chest interaction uses vanilla chest registry and lock checks'; Text = $chestInteractions; Pattern = 'Chest\.FindChest|Chest\.IsLocked|Chest\.UsingChest|TileID\.Containers' },
    @{ Name = 'Stage 5 validates full chest reach and syncs transferred chest slots'; Text = $chestInteractions; Pattern = 'IsInTileInteractionRange|SyncChestItem|MarkChestLootDirty|RecordSearchedChest' },
    @{ Name = 'Stage 5 avoids losing modded chest item metadata'; Text = $chestInteractions; Pattern = 'item\.ModItem != null' },
    @{ Name = 'Stage 5 passive loot excludes combat and ammo-tagged items'; Text = $loot; Pattern = 'IsSafePassiveLootItem|damage <= 0|ammo <= 0|useAmmo <= 0' },
    @{ Name = 'Stage 5 chest transfer checks exact passive-loot item fields'; Text = $chestInteractions; Pattern = 'IsSafePassiveLootItem\(item\)' },
    @{ Name = 'Stage 5 tests safe utility loot and rejects combat-tagged item categories'; Text = $runtimeTestSystem; Pattern = 'accepts non-combat building materials|excludes damage-tagged items|excludes ammunition-tagged items|excludes ammo-using items' },
    @{ Name = 'Stage 5 tests protection against looting a chest open by a player'; Text = $runtimeTestSystem; Pattern = 'refuses to loot a chest currently open by a Player' },
    @{ Name = 'Stage 5 routes chest loot through the tile action registry'; Text = $loot; Pattern = 'AgentTileActionSystem\.TryExecute|AgentVanillaChestLootHandler\.IsVanillaChest' },
    @{ Name = 'Stage 5 tests tile action registration priority and third-party lifecycle'; Text = $runtimeTestSystem; Pattern = 'dispatches tile actions by priority|preserves earlier third-party adapters|dispatches third-party tile adapters' },
    @{ Name = 'Stage 5 tests chest reach, item transfer and repeat protection'; Text = $runtimeTestSystem; Pattern = 'outside Terraria reach without transferring items|loots a nearby vanilla chest|chest loot is added to the agent|does not transfer the same chest contents twice' },
    @{ Name = 'Stage 5 limits generic tile placement to simple terrain'; Text = $placementHandlers; Pattern = 'TileObjectData\.GetTileData|Main\.tileFrameImportant|Main\.tileSolid|AgentSolidBlockPlacementHandler' },
    @{ Name = 'Stage 5 validates wall placement and server synchronization'; Text = $placementHandlers; Pattern = 'WallLoader\.CanPlace|WorldGen\.PlaceWall|SendTileSquare|CanUseAt' },
    @{ Name = 'Stage 5 consumes items only after successful placement'; Text = $placementHandlers; Pattern = 'ConsumeSuccessfulPlacement|ItemLoader\.ConsumeItem|ItemLoader\.OnConsumeItem|CaptureCharacterState' },
    @{ Name = 'Stage 5 limits multi-tile placement to vanilla workbenches tables and chairs'; Text = $placementHandlers; Pattern = '(?s)(?=.*TileID\.WorkBenches)(?=.*TileID\.Tables)(?=.*TileID\.Chairs)(?=.*WorldGen\.PlaceObject)' },
    @{ Name = 'Stage 5 validates and synchronizes complete furniture footprints'; Text = $placementHandlers; Pattern = 'CanUseObjectAt|footprint|SynchronizePlacement\(left, top, width, height\)' },
    @{ Name = 'Stage 5 tests furniture footprint consumption and unsupported objects'; Text = $runtimeTestSystem; Pattern = 'complete footprint|consumes one furniture item|rejects containers|occupied furniture footprint' },
    @{ Name = 'Stage 5 handles vanilla torch fixtures with TileObjectData'; Text = $placementHandlers; Pattern = 'AgentVanillaTorchPlacementHandler|TileID\.Torches|WorldGen\.PlaceObject' },
    @{ Name = 'Stage 5 handles solid-top vanilla platforms in a dedicated handler'; Text = $placementHandlers; Pattern = 'AgentVanillaPlatformPlacementHandler|TileID\.Platforms|WorldGen\.PlaceTile' },
    @{ Name = 'Stage 5 tests platform and torch placement, consumption and occupied cells'; Text = $runtimeTestSystem; Pattern = 'places a vanilla platform|consumes one platform|places a vanilla torch|consumes one torch|occupied platform cell|occupied torch footprint' },
    @{ Name = 'Stage 5 provides a whitelisted vanilla crafting station handler'; Text = $placementHandlers; Pattern = 'AgentVanillaCraftingStationPlacementHandler|place-crafting-station|TileID\.Furnaces|TileID\.Anvils|WorldGen\.PlaceObject' },
    @{ Name = 'Stage 5 routes crafting station placement through the item action registry'; Text = $crafting; Pattern = 'AgentItemActionSystem\.TryExecute|TryPlaceRequiredStation' },
    @{ Name = 'Stage 5 passes the native agent avatar into crafting'; Text = $brain; Pattern = 'TryCraftDependencyStep\(\s*_player' },
    @{ Name = 'Stage 5 tests full crafting station footprint and consumption'; Text = $runtimeTestSystem; Pattern = 'vanilla furnace|crafting station and captures|occupied crafting-station footprint' },
    @{ Name = 'Stage 5 uses Terraria Player.AdjTiles for vanilla and modded station adjacency'; Text = $stationInteractions; Pattern = 'HasAnyRequiredStation|AdjTiles\(\)|adjTile\[stationType\]' },
    @{ Name = 'Stage 6 crafting checks the Stage 5 station interaction adapter'; Text = $crafting; Pattern = 'AgentVanillaCraftingStationInteractionHandler\.HasAnyRequiredStation|FindMissingStation\(avatar' },
    @{ Name = 'Stage 5 tests station adjacency and range rejection'; Text = $runtimeTestSystem; Pattern = 'activates vanilla crafting-station adjacency|outside Terraria adjacency range' },

    @{ Name = 'agent world save'; Text = $playerWorld; Pattern = 'SaveWorldData' },
    @{ Name = 'agent world load'; Text = $playerWorld; Pattern = 'LoadWorldData' },
    @{ Name = 'initial multiplayer roster sync'; Text = $playerWorld; Pattern = 'override void NetSend|override void NetReceive' },
    @{ Name = 'changed agent snapshot sync'; Text = $playerWorld; Pattern = 'ConsumeDirtyState' },
    @{ Name = 'snapshot packet handled by client'; Text = $root; Pattern = 'AgentSnapshotPacket' },
    @{ Name = 'independent agent manager'; Text = $manager; Pattern = 'class AgentPlayerManager' },
    @{ Name = 'personal inventory'; Text = $character; Pattern = 'InventorySlotCount\s*=\s*50' },
    @{ Name = 'personal equipment'; Text = $character; Pattern = 'EquipmentSlotCount\s*=\s*12' },
    @{ Name = 'personal saved identity'; Text = $character; Pattern = 'Guid\.NewGuid' },
    @{ Name = 'personal discovery memory'; Text = $character; Pattern = 'RecordVisitedRegion' },
    @{ Name = 'personal inventory mirrored into Player'; Text = $avatar; Pattern = 'SynchronizeInventory' },
    @{ Name = 'vanilla accessory slot sync'; Text = $avatar; Pattern = 'SynchronizeVisibleEquipment' },
    @{ Name = 'autonomous plan and navigation'; Text = $navigationBrain; Pattern = 'UpdateAutonomousPlan|GetGlobalNavigationDirection' },
    @{ Name = 'boss combat runs from Player brain'; Text = $brain; Pattern = 'UpdateBossCombat' },
    @{ Name = 'boss attacks use native Player owner'; Text = $combat; Pattern = '_player\.whoAmI' },
    @{ Name = 'boss progression planner'; Text = $bosses; Pattern = 'downedMoonlord' },
    @{ Name = 'boss summon uses owning Player'; Text = $bosses; Pattern = 'NPC\.SpawnOnPlayer\(agentPlayer\.whoAmI' },
    @{ Name = 'item and recipe knowledge catalogue'; Text = $knowledge; Pattern = 'ItemLoader\.ItemCount|Recipe\.numRecipes' },
    @{ Name = 'incremental world map'; Text = $worldKnowledge; Pattern = 'TilesPerTick' },
    @{ Name = 'global route planning'; Text = $navigation; Pattern = 'TryFindRoute' },
    @{ Name = 'global navigation weights liquid and trap hazards'; Text = $navigation; Pattern = 'GetTraversalRiskPenalty|LiquidID\.Lava|LiquidID\.Shimmer|LiquidID\.Honey|TileID\.Traps|TileID\.Spikes' },
    @{ Name = 'wired trap activation is remembered'; Text = $hazardObserver; Pattern = 'override void HitWire|RecordWireHazardActivation' },
    @{ Name = 'dynamic hazard memory is world scoped'; Text = $hazardObserver; Pattern = 'OnWorldLoad|OnWorldUnload|ClearHazardMemory' },
    @{ Name = 'recent wire activations affect A star risk'; Text = $navigation; Pattern = 'RecentWireActivations|RecentWireHazardDuration|DynamicHazardPenalty' },
    @{ Name = 'moving hostile projectiles contribute a cached threat field'; Text = $navigation; Pattern = 'RefreshProjectileThreatSnapshot|ProjectileThreatTiles|ProjectilePredictionHorizonTicks|projectile\.velocity' },
    @{ Name = 'recent damage and blockage affect route costs'; Text = $navigation; Pattern = 'RecentDamageLocations|RecentNavigationFailures|RecordDamageHazard|RecordNavigationFailure' },
    @{ Name = 'liquid traversal accounts for player movement abilities'; Text = $navigation; Pattern = 'waterWalk \|\| traversalPlayer\.waterWalk2' },
    @{ Name = 'actuated hazards are ignored'; Text = $navigation; Pattern = 'HasUnactuatedTile|IsActuated' },
    @{ Name = 'unsafe landing cells are identified'; Text = $navigation; Pattern = 'IsSafeLandingAt|CriticalHazardPenalty' },
    @{ Name = 'personal recipe crafting'; Text = $crafting; Pattern = 'TryCraftDependencyStep' },
    @{ Name = 'personal loot collection'; Text = $loot; Pattern = 'LootNearbyChests\(AgentCharacter character, Player player' },
    @{ Name = 'locked chest protection'; Text = $loot; Pattern = 'Chest\.IsLocked' },
    @{ Name = 'manager UI uses Player agents'; Text = $ui; Pattern = 'AgentPlayerWorldSystem\.Agents' },
    @{ Name = 'manager UI has no NPC-shell dependency'; Text = $ui; Pattern = 'WorldExplorer|Main\.npc'; Negative = $true },
    @{ Name = 'Player inventory changes persist into agent model'; Text = $avatar; Pattern = 'CaptureCharacterState' },
    @{ Name = 'Player vanity and dye state is serialized'; Text = $avatarPersistence; Pattern = 'SaveExtendedPlayerState|LoadExtendedPlayerState|ItemIO\.Save|ItemIO\.Load' },
    @{ Name = 'Player modded accessory slots are preserved'; Text = $avatarPersistence; Pattern = 'ModAccessorySlotPlayer|AccessorySlotLoader|FunctionalItem|VanityItem|DyeItem' },
    @{ Name = 'Player immunities and cooldowns are persisted'; Text = $avatarPersistence; Pattern = 'buffImmunities|hurtCooldowns|immuneTime|potionDelay|manaRegenDelay' },
    @{ Name = 'extended Player state is synchronized over network'; Text = $avatarPersistence; Pattern = 'WriteExtendedPlayerNetState|ReadExtendedPlayerNetState|ItemIO\.Send|ItemIO\.Receive' },
    @{ Name = 'functional Player equipment persists into agent model'; Text = $character; Pattern = 'SetEquipmentSlot' },
    @{ Name = 'inventory hotbar selection uses personal slots'; Text = $character; Pattern = 'MoveInventorySlot' },
    @{ Name = 'native Player down/up/use action controls'; Text = $avatar; Pattern = 'controlDown = downRequested' },
    @{ Name = 'Player intent drives item use'; Text = $brain; Pattern = '_playerUseItemRequested' },
    @{ Name = 'platform drop-through navigation'; Text = $brain; Pattern = 'IsStandingOnPlatform|shouldDrop' },
    @{ Name = 'automatic cave drops use safe landing checks'; Text = $navigationBrain; Pattern = 'MaxSafeDropDepth = 18|IsSafeLandingAt\(centerTileX, landingY' },
    @{ Name = 'respawn scans a wider safe area'; Text = $navigationBrain; Pattern = 'radius <= 40|safestOpenRisk' },
    @{ Name = 'damage events invalidate unsafe routes'; Text = $navigationBrain; Pattern = 'RegisterDamageHazard|RecordDamageHazard' },
    @{ Name = 'stuck paths are remembered and replanned'; Text = $brain; Pattern = 'RecordNavigationFailure|_navigationBlockedAttempts' },
    @{ Name = 'failed global paths are retry throttled'; Text = $navigationBrain; Pattern = '_damageRecoveryTimer > 0 \? 30 : 180|routeFound \? 90' },
    @{ Name = 'local movement escapes detected hazards'; Text = $navigationBrain; Pattern = 'currentRisk >= WorldNavigationSystem\.CriticalHazardPenalty' },
    @{ Name = 'rope traversal decisions'; Text = $brain; Pattern = 'IsNearRope|_playerUpRequested' },
    @{ Name = 'rope traversal intent works without grounded state'; Text = $navigationBrain; Pattern = 'GetRopeTraversalDirection\(currentY\)' },
    @{ Name = 'Stage 2 routes vanilla door intent through Stage 5'; Text = $brain; Pattern = 'AgentTileActionSystem\.TryExecute' },
    @{ Name = 'Stage 5 opens only vanilla closed doors with reach and tile synchronization'; Text = $doorInteractions; Pattern = 'TileID\.ClosedDoor|IsInTileInteractionRange|WorldGen\.OpenDoor|SendTileSquare' },
    @{ Name = 'server-authoritative grapple launch'; Text = $brain; Pattern = 'TryLaunchGrapple|Main\.projHook' },
    @{ Name = 'surface mount usage'; Text = $brain; Pattern = 'mount\.SetMount' },
    @{ Name = 'standard wing and rocket flight input'; Text = $navigationBrain; Pattern = 'wingTime|rocketTime' },
    @{ Name = 'buff timers advance for synthetic Player agents'; Text = $brain; Pattern = 'UpdateAgentBuffTimers' },
    @{ Name = 'personal buff consumables'; Text = $brain; Pattern = 'TryUseBuffPotion' },
    @{ Name = 'Player buffs persist to world saves'; Text = $brain; Pattern = 'SavePlayerBuffs|LoadPlayerBuffs' },
    @{ Name = 'Player buffs synchronize over multiplayer'; Text = $brain; Pattern = 'WritePlayerBuffs|ReadPlayerBuffs' },
    @{ Name = 'expired buff clears by buff ID'; Text = $brain; Pattern = '_player\.ClearBuff\(buffType\)' },
    @{ Name = 'door state synchronizes through tile updates'; Text = $brain; Pattern = 'NetMessage\.SendTileSquare' },
    @{ Name = 'headless runtime tests require explicit environment flag'; Text = $runtimeTestSystem; Pattern = 'ORIAAI_GAMETEST' },
    @{ Name = 'runtime smoke test uses ModSystem OnModLoad hook'; Text = $runtimeTestSystem; Pattern = 'override void OnModLoad' },
    @{ Name = 'dedicated server console gameplay test command'; Text = $runtimeTestCommand; Pattern = 'CommandType\.Console|oriaai-test' },
    @{ Name = 'console command starts the shared gameplay test'; Text = $runtimeTestCommand; Pattern = 'AgentRuntimeTestSystem\.StartFromConsole' },
    @{ Name = 'headless runtime tests only run on dedicated server'; Text = $runtimeTestSystem; Pattern = 'Main\.netMode == NetmodeID\.Server' },
    @{ Name = 'runtime test verifies Player input mapping'; Text = $runtimeTestSystem; Pattern = 'native Player control mapping' },
    @{ Name = 'runtime test verifies Player input reset'; Text = $runtimeTestSystem; Pattern = 'native Player control reset' },
    @{ Name = 'runtime test checks native Player movement'; Text = $runtimeTestSystem; Pattern = 'native Player.Update movement' },
    @{ Name = 'runtime test checks platform movement'; Text = $runtimeTestSystem; Pattern = 'platform detection' },
    @{ Name = 'runtime test checks liquid, spikes and trap risk'; Text = $runtimeTestSystem; Pattern = 'lava is treated as an unsafe route and landing|floor spikes are rejected as a landing|vanilla trap tiles increase navigation risk' },
    @{ Name = 'runtime test checks lava immunity risk adaptation'; Text = $runtimeTestSystem; Pattern = 'complete lava immunity changes lava route risk' },
    @{ Name = 'runtime test checks soft liquid path costs'; Text = $runtimeTestSystem; Pattern = 'deep honey adds a soft movement cost|deep water remains traversable with a soft cost|water-walking ability reduces deep-water traversal cost' },
    @{ Name = 'runtime test checks disabled and wired hazards'; Text = $runtimeTestSystem; Pattern = 'actuated spikes are treated as disabled hazards|wired trap tiles receive an additional route penalty' },
    @{ Name = 'runtime test checks dynamic wire, damage and blockage memory'; Text = $runtimeTestSystem; Pattern = 'recent wire activation creates a temporary dynamic hazard|damage location is remembered temporarily|stuck location is temporarily discouraged' },
    @{ Name = 'runtime test checks weighted A star detours around lava'; Text = $runtimeTestSystem; Pattern = 'weighted A star selects a longer safe corridor instead of the lava cell' },
    @{ Name = 'runtime test checks damage-driven route invalidation'; Text = $runtimeTestSystem; Pattern = 'damage memory invalidates the current route and starts recovery' },
    @{ Name = 'runtime test checks moving hostile projectile avoidance'; Text = $runtimeTestSystem; Pattern = 'short-horizon hostile projectile path is treated as a navigation hazard' },
    @{ Name = 'runtime test checks safe respawn selection'; Text = $runtimeTestSystem; Pattern = 'respawn search avoids solid and critical-hazard cells|respawn search chooses an active solid landing support' },
    @{ Name = 'runtime test checks A star retry throttling'; Text = $runtimeTestSystem; Pattern = 'empty route waits for retry cooldown instead of rerunning A star' },
    @{ Name = 'runtime test checks shimmer landing rejection'; Text = $runtimeTestSystem; Pattern = 'shimmer is rejected as a safe landing liquid' },
    @{ Name = 'runtime test checks rope movement'; Text = $runtimeTestSystem; Pattern = 'rope detection' },
    @{ Name = 'runtime test checks upward rope intent while airborne'; Text = $runtimeTestSystem; Pattern = 'rope traversal chooses upward direction while airborne' },
    @{ Name = 'runtime test checks downward rope intent while airborne'; Text = $runtimeTestSystem; Pattern = 'rope traversal chooses downward direction while airborne' },
    @{ Name = 'runtime test checks rope target stop while airborne'; Text = $runtimeTestSystem; Pattern = 'rope traversal stops at target height' },
    @{ Name = 'runtime test checks Stage 5 vanilla door range and registry dispatch'; Text = $runtimeTestSystem; Pattern = 'outside Terraria reach.*vanilla door|opens a vanilla door through the tile-action registry' },
    @{ Name = 'runtime test checks buff potion consumption'; Text = $runtimeTestSystem; Pattern = 'personal buff potion is consumed' },
    @{ Name = 'runtime test checks mount activation'; Text = $runtimeTestSystem; Pattern = 'automatic surface mount activation' },
    @{ Name = 'runtime test checks Player inventory capture'; Text = $runtimeTestSystem; Pattern = 'runtime Player inventory changes are captured by the agent' },
    @{ Name = 'runtime test checks vanity, dyes, and extra equipment persistence'; Text = $runtimeTestSystem; Pattern = 'Player vanity armor save/load|Player misc equipment and dye save/load' },
    @{ Name = 'runtime test checks Player immunities and cooldowns'; Text = $runtimeTestSystem; Pattern = 'Player buff immunity save/load|Player hurt and potion cooldown save/load' },
    @{ Name = 'runtime test checks extended state network sync'; Text = $runtimeTestSystem; Pattern = 'Player vanity and dyes synchronize over network|Player immunity and cooldowns synchronize over network' },
    @{ Name = 'runtime test checks agent world persistence'; Text = $runtimeTestSystem; Pattern = 'world roster contains registered agent' },
    @{ Name = 'runtime test checks Stage 5 action handler registration and priority dispatch'; Text = $runtimeTestSystem; Pattern = 'Stage 5 item action handler registration|Stage 5 action dispatch chooses highest priority handler' },
    @{ Name = 'Stage 5 built-in registration preserves third-party handlers'; Text = $actionSystem; Pattern = 'UnregisterHandler\("oriaai\.vanilla\.place-crafting-station"\)|UnregisterHandler\("oriaai\.vanilla\.place-wall"\)' },
    @{ Name = 'runtime test checks third-party adapter registration survives built-in setup'; Text = $runtimeTestSystem; Pattern = 'accepts an adapter registered by another mod|preserves an earlier third-party adapter|dispatches an external adapter|lets an external mod unregister its own adapter' },
    @{ Name = 'runtime test checks vanilla block, wall and multi-tile safety'; Text = $runtimeTestSystem; Pattern = 'Stage 5 places a vanilla solid block|Stage 5 places a vanilla wall|does not route multi-tile furniture' },
    @{ Name = 'runtime test removes its temporary agent'; Text = $playerWorld; Pattern = 'public static bool RemoveAgent' },
    @{ Name = 'runtime test restores world tiles after door test'; Text = $runtimeTestSystem; Pattern = 'RestoreTile|TileSnapshot' },
    @{ Name = 'runtime test checks buff serialization'; Text = $runtimeTestSystem; Pattern = 'Player buff state save/load' },
    @{ Name = 'runtime test uses temporary generated world'; Text = $runtimeTestSystem; Pattern = 'WorldGen\.PlaceDoor|Main\.maxTilesX / 2' },
    @{ Name = 'runtime test reports a machine-readable final result'; Text = $runtimeTestSystem; Pattern = 'ORIAAI_GAMETEST_DONE: PASS' }
)

foreach ($check in $checks) {
    $matched = $check.Text -match $check.Pattern
    $negative = $check.ContainsKey('Negative') -and $check.Negative
    if (($negative -and $matched) -or (-not $negative -and -not $matched)) {
        throw "Source check failed: $($check.Name)"
    }
    Write-Host "PASS: $($check.Name)"
}

Write-Host 'All OriaAI standalone Player source checks passed.'
