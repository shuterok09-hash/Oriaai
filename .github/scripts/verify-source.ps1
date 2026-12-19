$ErrorActionPreference = 'Stop'

$requiredFiles = @(
    'OriaAI.cs',
    'build.txt',
    'Content/Agents/AgentCharacter.cs',
    'Content/Agents/AgentPlayerAvatar.cs',
    'Content/Knowledge/TerrariaKnowledgeCatalog.cs',
    'Content/Knowledge/WorldKnowledgeGlobalTile.cs',
    'Content/Systems/WorldKnowledgeSystem.cs',
    'Content/Systems/WorldNavigationSystem.cs',
    'Content/Agents/AgentGoalPlanner.cs',
    'Content/Agents/AgentCraftingSystem.cs',
    'Content/Agents/AgentBossProgressionSystem.cs',
    'Content/Agents/AgentLootSystem.cs',
    'Content/NPCs/WorldExplorer.cs',
    'Content/Systems/WorldExplorerManager.cs',
    'Content/Systems/AgentPlayerWorldSystem.cs',
    'Content/Systems/OriaAIWorldSystem.cs',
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

$npcSource = Get-Content 'Content/NPCs/WorldExplorer.cs' -Raw
$managerSource = Get-Content 'Content/Systems/WorldExplorerManager.cs' -Raw
if ($npcSource -match 'TransferStoredResourcesToWarehouse|ShouldReturnToBase|BeginNewExpedition' -or
    $managerSource -match 'Warehouse|warehouse|DepositToPlayer') {
    throw 'Old warehouse / mining-expedition economy must not return to OriaAI.'
}

if (Test-Path 'Commands/OriaAICommand.cs') {
    throw 'Legacy chat command file still exists. The manager must be controlled by the in-game UI.'
}

$root = Get-Content 'OriaAI.cs' -Raw
$manager = Get-Content 'Content/Systems/WorldExplorerManager.cs' -Raw
$world = Get-Content 'Content/Systems/OriaAIWorldSystem.cs' -Raw
$npc = Get-Content 'Content/NPCs/WorldExplorer.cs' -Raw
$ui = Get-Content 'UI/AgentManagerUI.cs' -Raw
$player = Get-Content 'Common/Players/OriaAIPlayer.cs' -Raw
$avatar = Get-Content 'Content/Agents/AgentPlayerAvatar.cs' -Raw
$playerWorld = Get-Content 'Content/Systems/AgentPlayerWorldSystem.cs' -Raw

$checks = @(
    @{ Name = 'client/server packet handling'; Text = $root; Pattern = 'HandlePacket' },
    @{ Name = 'server-authoritative agent creation'; Text = $manager; Pattern = 'NPC\.NewNPC' },
    @{ Name = 'persistent visual agent'; Text = $npc; Pattern = 'NeedSaving\(\)' },
    @{ Name = 'separate player-like character model'; Text = (Get-Content 'Content/Agents/AgentCharacter.cs' -Raw); Pattern = 'class AgentCharacter' },
    @{ Name = 'personal inventory and equipment'; Text = (Get-Content 'Content/Agents/AgentCharacter.cs' -Raw); Pattern = 'InventorySlotCount = 50' },
    @{ Name = 'native Terraria Player avatar'; Text = $avatar; Pattern = 'class AgentPlayerAvatar : Player' },
    @{ Name = 'native player equipment slots'; Text = $avatar; Pattern = 'SynchronizeVisibleEquipment' },
    @{ Name = 'all seven vanilla accessory slots'; Text = (Get-Content 'Content/Agents/AgentCharacter.cs' -Raw); Pattern = 'EquipmentSlotCount = 12' },
    @{ Name = 'legacy equipment slots migrated'; Text = (Get-Content 'Content/Agents/AgentCharacter.cs' -Raw); Pattern = 'savedSchema < 4' },
    @{ Name = 'personal inventory mirrored into Player'; Text = $avatar; Pattern = 'SynchronizeInventory' },
    @{ Name = 'base and effective health maxima are separate'; Text = (Get-Content 'Content/Agents/AgentCharacter.cs' -Raw); Pattern = 'EffectiveMaxLife' },
    @{ Name = 'base and effective mana maxima are separate'; Text = (Get-Content 'Content/Agents/AgentCharacter.cs' -Raw); Pattern = 'EffectiveMaxMana' },
    @{ Name = 'normal player update lifecycle'; Text = $playerWorld; Pattern = 'PreUpdatePlayers' },
    @{ Name = 'player update lifecycle restored'; Text = $playerWorld; Pattern = 'PostUpdatePlayers' },
    @{ Name = 'AI sends native player controls'; Text = $avatar; Pattern = 'SetAgentControls' },
    @{ Name = 'player locomotion copied to persistent actor'; Text = $npc; Pattern = 'CapturePlayerAvatarMovement' },
    @{ Name = 'stable per-agent visual identity'; Text = $avatar; Pattern = 'ApplyStableAppearance' },
    @{ Name = 'persistent Main.player registration'; Text = $playerWorld; Pattern = 'Main\.player\[entry\.Slot\] = entry\.Avatar' },
    @{ Name = 'registered avatar stays active through all world phases'; Text = $playerWorld; Pattern = 'RegisteredPlayers' },
    @{ Name = 'release Player slot when agent is removed'; Text = $playerWorld; Pattern = 'ReleasePlayerSlot' },
    @{ Name = 'NPC controller is hidden from the world renderer'; Text = $npc; Pattern = 'NPC\.hide = true' },
    @{ Name = 'temporary Player slot masking removed'; Text = $playerWorld; Pattern = 'RestorePlayers|MaskActiveAgents|DrawPlayerAvatar'; Negative = $true },
    @{ Name = 'avatar health forwarded to agent'; Text = $npc; Pattern = 'CapturePlayerAvatarState' },
    @{ Name = 'live item knowledge catalogue'; Text = (Get-Content 'Content/Knowledge/TerrariaKnowledgeCatalog.cs' -Raw); Pattern = 'ItemLoader\.ItemCount' },
    @{ Name = 'live recipe registry catalogue'; Text = (Get-Content 'Content/Knowledge/TerrariaKnowledgeCatalog.cs' -Raw); Pattern = 'Recipe\.numRecipes' },
    @{ Name = 'recipe ingredient index'; Text = (Get-Content 'Content/Knowledge/TerrariaKnowledgeCatalog.cs' -Raw); Pattern = 'RecipesByIngredient' },
    @{ Name = 'tool stats knowledge'; Text = (Get-Content 'Content/Knowledge/TerrariaKnowledgeCatalog.cs' -Raw); Pattern = 'sample\.pick' },
    @{ Name = 'boss progression knowledge'; Text = (Get-Content 'Content/Knowledge/TerrariaKnowledgeCatalog.cs' -Raw); Pattern = 'BuildBossCatalog' },
    @{ Name = 'town NPC services catalogue'; Text = (Get-Content 'Content/Knowledge/TerrariaKnowledgeCatalog.cs' -Raw); Pattern = 'BuildTownNpcCatalog' },
    @{ Name = 'world event catalogue'; Text = (Get-Content 'Content/Knowledge/TerrariaKnowledgeCatalog.cs' -Raw); Pattern = 'BuildEventCatalog' },
    @{ Name = 'town NPC service catalogue'; Text = (Get-Content 'Content/Knowledge/TerrariaKnowledgeCatalog.cs' -Raw); Pattern = 'BuildTownNpcCatalog' },
    @{ Name = 'world event catalogue'; Text = (Get-Content 'Content/Knowledge/TerrariaKnowledgeCatalog.cs' -Raw); Pattern = 'BuildEventCatalog' },
    @{ Name = 'incremental full world scan'; Text = (Get-Content 'Content/Systems/WorldKnowledgeSystem.cs' -Raw); Pattern = 'TilesPerTick' },
    @{ Name = '64 tile world region index'; Text = (Get-Content 'Content/Systems/WorldKnowledgeSystem.cs' -Raw); Pattern = 'RegionSize = 64' },
    @{ Name = 'global biome and layer map'; Text = (Get-Content 'Content/Systems/WorldKnowledgeSystem.cs' -Raw); Pattern = 'WorldBiomeFlags' },
    @{ Name = 'exact ore tile coordinates'; Text = (Get-Content 'Content/Systems/WorldKnowledgeSystem.cs' -Raw); Pattern = 'OreLocations\.Add' },
    @{ Name = 'chest coordinates and loot'; Text = (Get-Content 'Content/Systems/WorldKnowledgeSystem.cs' -Raw); Pattern = 'ChestLootIndex' },
    @{ Name = 'landmark indexing'; Text = (Get-Content 'Content/Systems/WorldKnowledgeSystem.cs' -Raw); Pattern = 'PointsOfInterest' },
    @{ Name = 'whole world map persistence'; Text = (Get-Content 'Content/Systems/WorldKnowledgeSystem.cs' -Raw); Pattern = 'SaveWorldData' },
    @{ Name = 'dirty region map updates'; Text = (Get-Content 'Content/Knowledge/WorldKnowledgeGlobalTile.cs' -Raw); Pattern = 'MarkTileDirty' },
    @{ Name = 'nearest ore query'; Text = (Get-Content 'Content/Systems/WorldKnowledgeSystem.cs' -Raw); Pattern = 'TryFindNearestOre' },
    @{ Name = 'nearest chest loot query'; Text = (Get-Content 'Content/Systems/WorldKnowledgeSystem.cs' -Raw); Pattern = 'TryFindNearestChestWithItem' },
    @{ Name = 'nearest chest loot query'; Text = (Get-Content 'Content/Systems/WorldKnowledgeSystem.cs' -Raw); Pattern = 'TryFindNearestChestWithItem' },
    @{ Name = 'sky island landmark query'; Text = (Get-Content 'Content/Systems/WorldKnowledgeSystem.cs' -Raw); Pattern = 'WorldPointOfInterestKind.SkyIsland' },
    @{ Name = 'knowledge and map shown in UI'; Text = $ui; Pattern = 'WorldKnowledgeSystem\.MapStatus' },
    @{ Name = 'global A-star navigation'; Text = (Get-Content 'Content/Systems/WorldNavigationSystem.cs' -Raw); Pattern = 'MaximumExpandedNodes' },
    @{ Name = 'bounded route search over walkable cells'; Text = (Get-Content 'Content/Systems/WorldNavigationSystem.cs' -Raw); Pattern = 'TryFindRoute' },
    @{ Name = 'independent recipe goal planner'; Text = (Get-Content 'Content/Agents/AgentGoalPlanner.cs' -Raw); Pattern = 'class AgentGoalPlanner' },
    @{ Name = 'recipe group alternative handling'; Text = (Get-Content 'Content/Agents/AgentGoalPlanner.cs' -Raw); Pattern = 'RecipeGroup\.recipeGroups' },
    @{ Name = 'progression-aware tool goals'; Text = (Get-Content 'Content/Agents/AgentGoalPlanner.cs' -Raw); Pattern = 'SelectNextPickaxe' },
    @{ Name = 'personal inventory-only planning'; Text = (Get-Content 'Content/Agents/AgentGoalPlanner.cs' -Raw); Pattern = 'character\.CountItem' },
    @{ Name = 'plan and navigation shown per agent'; Text = $ui; Pattern = 'GoalPlanSummary' },
    @{ Name = 'personal live recipe crafting'; Text = (Get-Content 'Content/Agents/AgentCraftingSystem.cs' -Raw); Pattern = 'TryCraftDependencyStep' },
    @{ Name = 'crafting uses private agent inventory'; Text = (Get-Content 'Content/Agents/AgentCraftingSystem.cs' -Raw); Pattern = 'character\.RemoveItem' },
    @{ Name = 'crafting recipe groups and conditions'; Text = (Get-Content 'Content/Agents/AgentCraftingSystem.cs' -Raw); Pattern = 'RecipeLoader\.RecipeAvailable' },
    @{ Name = 'recipe callbacks and OnCraft hooks'; Text = (Get-Content 'Content/Agents/AgentCraftingSystem.cs' -Raw); Pattern = 'RecipeLoader\.OnCraft' },
    @{ Name = 'crafting station world index'; Text = (Get-Content 'Content/Systems/WorldKnowledgeSystem.cs' -Raw); Pattern = 'TryFindNearestCraftingStation' },
    @{ Name = 'boss sequence progression planner'; Text = (Get-Content 'Content/Agents/AgentBossProgressionSystem.cs' -Raw); Pattern = 'downedMoonlord' },
    @{ Name = 'boss encounter active target detection'; Text = (Get-Content 'Content/Agents/AgentBossProgressionSystem.cs' -Raw); Pattern = 'TryFindActiveBoss' },
    @{ Name = 'personal summon item spending'; Text = (Get-Content 'Content/Agents/AgentBossProgressionSystem.cs' -Raw); Pattern = 'character\.RemoveItem\(summonItem' },
    @{ Name = 'NPC attacks active bosses'; Text = $npc; Pattern = 'UpdateBossCombat' },
    @{ Name = 'NPC uses agent personal weapon'; Text = $npc; Pattern = 'GetBestWeaponItemType' },
    @{ Name = 'crafting and encounter goals navigate'; Text = $npc; Pattern = 'AgentGoalType\.DefeatBoss' },
    @{ Name = 'dynamic useful item pickup'; Text = (Get-Content 'Content/Agents/AgentLootSystem.cs' -Raw); Pattern = 'IsUsefulItemType' },
    @{ Name = 'player drop protection'; Text = (Get-Content 'Content/Agents/AgentLootSystem.cs' -Raw); Pattern = 'playerExclusionDistance' },
    @{ Name = 'personal chest loot'; Text = (Get-Content 'Content/Agents/AgentLootSystem.cs' -Raw); Pattern = 'LootNearbyChests' },
    @{ Name = 'bounded periodic chest scan'; Text = (Get-Content 'Content/NPCs/WorldExplorer.cs' -Raw); Pattern = '_chestLootTimer = 12' },
    @{ Name = 'locked and player-open chest protection'; Text = (Get-Content 'Content/Agents/AgentLootSystem.cs' -Raw); Pattern = 'Chest\.IsLocked' },
    @{ Name = 'chests near real players remain untouched'; Text = (Get-Content 'Content/Agents/AgentLootSystem.cs' -Raw); Pattern = 'chestPlayerExclusionDistance' },
    @{ Name = 'multiplayer chest slot synchronization'; Text = (Get-Content 'Content/Agents/AgentLootSystem.cs' -Raw); Pattern = 'SyncChestItem' },
    @{ Name = 'per-agent searched chest memory'; Text = (Get-Content 'Content/Agents/AgentCharacter.cs' -Raw); Pattern = '_searchedChestKeys' },
    @{ Name = 'equipment improvement decisions'; Text = (Get-Content 'Content/Agents/AgentCharacter.cs' -Raw); Pattern = 'TryAutoEquipBest' },
    @{ Name = 'personal healing potion management'; Text = (Get-Content 'Content/Agents/AgentCharacter.cs' -Raw); Pattern = 'TryUseBestHealingPotion' },
    @{ Name = 'automatic cave torch placement'; Text = $npc; Pattern = 'TryPlacePersonalTorch' },
    @{ Name = 'chest contents index refresh'; Text = (Get-Content 'Content/Systems/WorldKnowledgeSystem.cs' -Raw); Pattern = 'MarkChestLootDirty' },
    @{ Name = 'personal collection status in UI'; Text = $ui; Pattern = 'SurvivalStatus' },
    @{ Name = 'no warehouse or expedition loop'; Text = $npc + $manager; Pattern = 'Warehouse|warehouse|ShouldReturnToBase|BeginNewExpedition'; Negative = $true },
    @{ Name = 'manager keybind'; Text = $player; Pattern = 'OpenManagerKeybind' },
    @{ Name = 'chatless control'; Text = $ui; Pattern = 'Remove all agents' },
@{ Name = 'damageable agent with equipment defence'; Text = $npc; Pattern = 'NPC\.dontTakeDamage = false' },
    @{ Name = 'agent lethal-hit recovery state'; Text = $npc; Pattern = 'override bool CheckDead\(\)' },
    @{ Name = 'recovery preserves personal character'; Text = $npc; Pattern = 'FindSafeRespawnPosition' },
    @{ Name = 'hazard exposure enabled'; Text = $npc; Pattern = 'NPC\.lavaImmune = false' },
    @{ Name = 'health synchronized with live NPC'; Text = $npc; Pattern = 'SyncCharacterVitalsFromNpc' },
    @{ Name = 'required station placement from private inventory'; Text = (Get-Content 'Content/Agents/AgentCraftingSystem.cs' -Raw); Pattern = 'TryPlaceRequiredStation' },
    @{ Name = 'station object uses tModLoader placement'; Text = (Get-Content 'Content/Agents/AgentCraftingSystem.cs' -Raw); Pattern = 'WorldGen\.PlaceObject' },
    @{ Name = 'station recipe dependencies are planned'; Text = (Get-Content 'Content/Agents/AgentGoalPlanner.cs' -Raw); Pattern = 'Crafting-station preparation' },
    @{ Name = 'boss summons use the owning agent Player avatar'; Text = (Get-Content 'Content/Agents/AgentBossProgressionSystem.cs' -Raw); Pattern = 'IsAgentPlayerActive' },
    @{ Name = 'boss summon uses owning Player index'; Text = (Get-Content 'Content/Agents/AgentBossProgressionSystem.cs' -Raw); Pattern = 'NPC\.SpawnOnPlayer\(agentPlayer\.whoAmI' }
)


foreach ($check in $checks) {
    $matched = $check.Text -match $check.Pattern
    if (($check.ContainsKey('Negative') -and $check.Negative -and $matched) -or
        (-not ($check.ContainsKey('Negative') -and $check.Negative) -and -not $matched)) {
        throw "Source check failed: $($check.Name)"
    }
    Write-Host "PASS: $($check.Name)"
}

Write-Host 'All OriaAI source checks passed.'
