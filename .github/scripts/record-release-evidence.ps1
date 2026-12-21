$ErrorActionPreference = 'Stop'
$root = Join-Path $env:RUNNER_TEMP 'OriaAI-Installer'
$package = Join-Path $root 'OriaAI.tmod'
$installer = Join-Path $root 'install-built-mod.bat'
$result = (Get-Content (Join-Path $env:RUNNER_TEMP 'oriaai-gametest-result.txt') -Raw).Trim()
if ($result -cne 'ORIAAI_GAMETEST_DONE: PASS') { throw "Cannot certify unsuccessful run: $result" }
$progress = @(Get-Content (Join-Path $env:RUNNER_TEMP 'oriaai-gametest-progress.txt'))
$passes = @($progress | Where-Object { $_ -clike 'ORIAAI_GAMETEST_PASS: *' })
$failures = @($progress | Where-Object { $_ -clike 'ORIAAI_GAMETEST_FAIL: *' })
if ($failures.Count -ne 0) { throw 'The runtime transcript contains failed assertions.' }
foreach ($required in @(
    'native Player slot registration',
    'native Player.Update movement',
    'Stage 10 durable Player checkpoint at step 1200',
    'Stage 10 complete Player network checkpoint at step 1200',
    'Stage 10 completed 1200 Player phases and four persistence checkpoints'
)) {
    if ($passes -cnotcontains "ORIAAI_GAMETEST_PASS: $required") {
        throw "Runtime evidence missing: $required"
    }
}

$sourceCommit = (git rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0 -or $sourceCommit -cne $env:GITHUB_SHA) { throw 'Checkout and workflow commit disagree.' }
if ([string]::IsNullOrWhiteSpace($env:TML_RELEASE)) { throw 'Missing verified tModLoader version.' }
$hash = (Get-FileHash $package -Algorithm SHA256).Hash.ToLowerInvariant()
$installerHash = (Get-FileHash $installer -Algorithm SHA256).Hash.ToLowerInvariant()
$runUrl = "$env:GITHUB_SERVER_URL/$env:GITHUB_REPOSITORY/actions/runs/$env:GITHUB_RUN_ID"
$proof = [ordered]@{
    repository = $env:GITHUB_REPOSITORY
    testedCommit = $sourceCommit
    gitRef = $env:GITHUB_REF
    workflow = $runUrl
    runAttempt = $env:GITHUB_RUN_ATTEMPT
    tModLoader = $env:TML_RELEASE
    package = 'OriaAI.tmod'
    sizeBytes = (Get-Item $package).Length
    sha256 = $hash
    installerSha256 = $installerHash
    runtime = $result
    assertionsPassed = $passes.Count
    playerPhases = 1200
    persistenceCheckpoints = 4
    coverage = 'Dedicated-server fixtures; no interactive client or unattended full-campaign claim.'
}
$proof | ConvertTo-Json | Set-Content (Join-Path $root 'build-info.json') -Encoding utf8NoBOM
@("$hash  OriaAI.tmod", "$installerHash  install-built-mod.bat") |
    Set-Content (Join-Path $root 'SHA256SUMS.txt') -Encoding ascii
$passes | Set-Content (Join-Path $root 'runtime-checks.txt') -Encoding utf8NoBOM
@('### Verified OriaAI', '', "Source: $sourceCommit", '', "tModLoader: $env:TML_RELEASE",
    '', "$($passes.Count) dedicated-server assertions passed.",
    '', "OriaAI.tmod SHA-256: $hash") >> $env:GITHUB_STEP_SUMMARY
