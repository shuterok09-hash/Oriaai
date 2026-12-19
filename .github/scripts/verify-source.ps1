$ErrorActionPreference = 'Stop'

$requiredFiles = @(
    'OriaAI.cs',
    'build.txt',
    'Content/NPCs/WorldExplorer.cs',
    'Content/Systems/WorldExplorerManager.cs',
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

if (Test-Path 'Commands/OriaAICommand.cs') {
    throw 'Legacy chat command file still exists. The manager must be controlled by the in-game UI.'
}

$root = Get-Content 'OriaAI.cs' -Raw
$manager = Get-Content 'Content/Systems/WorldExplorerManager.cs' -Raw
$world = Get-Content 'Content/Systems/OriaAIWorldSystem.cs' -Raw
$npc = Get-Content 'Content/NPCs/WorldExplorer.cs' -Raw
$ui = Get-Content 'UI/AgentManagerUI.cs' -Raw
$player = Get-Content 'Common/Players/OriaAIPlayer.cs' -Raw

$checks = @(
    @{ Name = 'client/server packet handling'; Text = $root; Pattern = 'HandlePacket' },
    @{ Name = 'server-authoritative creation'; Text = $manager; Pattern = 'NPC\.NewNPC' },
    @{ Name = 'persistent explorer'; Text = $npc; Pattern = 'NeedSaving\(\)' },
    @{ Name = 'exploration memory'; Text = $npc; Pattern = 'knownTerrainTypes' },
    @{ Name = 'visited region memory'; Text = $npc; Pattern = 'visitedRegions' },
    @{ Name = 'stuck recovery'; Text = $npc; Pattern = '_stuckTimer' },
    @{ Name = 'world pause persistence'; Text = $world; Pattern = 'SaveWorldData' },
    @{ Name = 'pause packet'; Text = $root; Pattern = 'TogglePausePacket' },
    @{ Name = 'pause state sync'; Text = $root; Pattern = 'RequestPauseStatePacket' },
    @{ Name = 'resource drop pickup'; Text = $npc; Pattern = 'CollectNearbyResourceDrops' },
    @{ Name = 'persistent carried stock'; Text = $npc; Pattern = 'resourceStock' },
    @{ Name = 'stock network sync'; Text = $npc; Pattern = 'SendExtraAI' },
    @{ Name = 'player deposit packet'; Text = $root; Pattern = 'DepositResourcesPacket' },
    @{ Name = 'player deposit action'; Text = $manager; Pattern = 'DepositToPlayer' },
    @{ Name = 'deposit manager button'; Text = $ui; Pattern = 'Deposit carried materials' },
    @{ Name = 'cave entrance detection'; Text = $npc; Pattern = 'FindNearbyCaveOpeningDirection' },
    @{ Name = 'safe cave descent'; Text = $npc; Pattern = 'HasSafeDropAt' },
    @{ Name = 'ore target search'; Text = $npc; Pattern = 'FindNearbyOreDirection' },
    @{ Name = 'real tile mining'; Text = $npc; Pattern = 'WorldGen\.KillTile' },
    @{ Name = 'mined tile network sync'; Text = $npc; Pattern = 'SendTileSquare' },
    @{ Name = 'saved expedition home'; Text = $npc; Pattern = 'homePosition' },
    @{ Name = 'breadcrumb route recording'; Text = $npc; Pattern = 'routeCheckpoints' },
    @{ Name = 'automatic cargo and depth return'; Text = $npc; Pattern = 'ShouldReturnToBase' },
    @{ Name = 'return route following'; Text = $npc; Pattern = 'RunReturnBrain' },
    @{ Name = 'automatic next expedition'; Text = $npc; Pattern = 'BeginNewExpedition' },
    @{ Name = 'tiered pickaxe progression'; Text = $npc; Pattern = 'UpdatePickaxeTier' },
    @{ Name = 'hardmode ore gating'; Text = $npc; Pattern = 'TileID.Chlorophyte' },
    @{ Name = 'world warehouse persistence'; Text = $world; Pattern = 'SaveWarehouse' },
    @{ Name = 'warehouse withdrawal packet'; Text = $root; Pattern = 'WithdrawWarehousePacket' },
    @{ Name = 'warehouse UI action'; Text = $ui; Pattern = 'Withdraw warehouse to my inventory' },
    @{ Name = 'persistent mining counters'; Text = $npc; Pattern = 'tilesMined' },
    @{ Name = 'cargo preserved when removing explorers'; Text = $manager; Pattern = 'DepositToPlayer\(recipient\)' },
    @{ Name = 'pause manager button'; Text = $ui; Pattern = 'Pause / resume explorers' },
    @{ Name = 'manager keybind'; Text = $player; Pattern = 'OpenManagerKeybind' },
    @{ Name = 'chatless control'; Text = $ui; Pattern = 'Remove all explorers' }
)

foreach ($check in $checks) {
    if ($check.Text -notmatch $check.Pattern) {
        throw "Source check failed: $($check.Name)"
    }
    Write-Host "PASS: $($check.Name)"
}

Write-Host 'All OriaAI source checks passed.'
