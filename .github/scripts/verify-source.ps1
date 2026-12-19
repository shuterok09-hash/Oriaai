$ErrorActionPreference = 'Stop'

$requiredFiles = @(
    'OriaAI.cs',
    'build.txt',
    'Content/NPCs/WorldExplorer.cs',
    'Content/Systems/WorldExplorerManager.cs',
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
$npc = Get-Content 'Content/NPCs/WorldExplorer.cs' -Raw
$ui = Get-Content 'UI/AgentManagerUI.cs' -Raw
$player = Get-Content 'Common/Players/OriaAIPlayer.cs' -Raw

$checks = @(
    @{ Name = 'client/server packet handling'; Text = $root; Pattern = 'HandlePacket' },
    @{ Name = 'server-authoritative creation'; Text = $manager; Pattern = 'NPC\.NewNPC' },
    @{ Name = 'persistent explorer'; Text = $npc; Pattern = 'NeedSaving\(\)' },
    @{ Name = 'exploration memory'; Text = $npc; Pattern = 'knownTerrainTypes' },
    @{ Name = 'manager buttons'; Text = $ui; Pattern = 'Create 3 explorers' },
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
