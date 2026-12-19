$ErrorActionPreference = 'Stop'

$requiredFiles = @(
    'OriaAI.cs',
    'build.txt',
    'Content/Agents/AgentCharacter.cs',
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

$checks = @(
    @{ Name = 'client/server packet handling'; Text = $root; Pattern = 'HandlePacket' },
    @{ Name = 'server-authoritative agent creation'; Text = $manager; Pattern = 'NPC\.NewNPC' },
    @{ Name = 'persistent visual agent'; Text = $npc; Pattern = 'NeedSaving\(\)' },
    @{ Name = 'separate player-like character model'; Text = (Get-Content 'Content/Agents/AgentCharacter.cs' -Raw); Pattern = 'class AgentCharacter' },
    @{ Name = 'personal inventory'; Text = (Get-Content 'Content/Agents/AgentCharacter.cs' -Raw); Pattern = 'InventorySlotCount = 50' },
    @{ Name = 'personal equipment'; Text = (Get-Content 'Content/Agents/AgentCharacter.cs' -Raw); Pattern = 'EquipmentSlotCount = 10' },
    @{ Name = 'starter tools and supplies'; Text = (Get-Content 'Content/Agents/AgentCharacter.cs' -Raw); Pattern = 'AddStarterInventory' },
    @{ Name = 'real pickaxe power from inventory'; Text = (Get-Content 'Content/Agents/AgentCharacter.cs' -Raw); Pattern = 'BestPickaxePower' },
    @{ Name = 'autonomous goal state'; Text = (Get-Content 'Content/Agents/AgentCharacter.cs' -Raw); Pattern = 'AgentGoalType' },
    @{ Name = 'progression state'; Text = (Get-Content 'Content/Agents/AgentCharacter.cs' -Raw); Pattern = 'AgentProgressionStage' },
    @{ Name = 'personal identity persistence'; Text = (Get-Content 'Content/Agents/AgentCharacter.cs' -Raw); Pattern = 'Guid\.NewGuid' },
    @{ Name = 'personal character save'; Text = (Get-Content 'Content/Agents/AgentCharacter.cs' -Raw); Pattern = 'public TagCompound Save\(' },
    @{ Name = 'personal character network sync'; Text = (Get-Content 'Content/Agents/AgentCharacter.cs' -Raw); Pattern = 'WriteNetState' },
    @{ Name = 'agent character integrated with NPC'; Text = $npc; Pattern = 'AgentCharacter Character' },
    @{ Name = 'per-agent discovery memory'; Text = $npc; Pattern = 'RecordVisitedRegion' },
    @{ Name = 'real tile mining'; Text = $npc; Pattern = 'WorldGen\.KillTile' },
    @{ Name = 'mined tile network sync'; Text = $npc; Pattern = 'SendTileSquare' },
    @{ Name = 'resource pickup enters personal inventory'; Text = $npc; Pattern = '_character\.TryAddItem' },
    @{ Name = 'legacy save migration'; Text = $npc; Pattern = 'resourceStock' },
    @{ Name = 'world pause persistence'; Text = $world; Pattern = 'SaveWorldData' },
    @{ Name = 'pause packet'; Text = $root; Pattern = 'TogglePausePacket' },
    @{ Name = 'pause state sync'; Text = $root; Pattern = 'RequestPauseStatePacket' },
    @{ Name = 'manager reads personal state'; Text = $ui; Pattern = 'character\.GetInventorySummary' },
    @{ Name = 'manager keybind'; Text = $player; Pattern = 'OpenManagerKeybind' },
    @{ Name = 'chatless control'; Text = $ui; Pattern = 'Remove all agents' }
)

foreach ($check in $checks) {
    if ($check.Text -notmatch $check.Pattern) {
        throw "Source check failed: $($check.Name)"
    }
    Write-Host "PASS: $($check.Name)"
}

Write-Host 'All OriaAI source checks passed.'
