<#
.SYNOPSIS
Prepares deterministic checkpoints, then runs the hidden Player scenario suite.
.DESCRIPTION
Preparation runs first, with at most two CLI processes and a separate 1800-second
budget per route. Player phases run sequentially with a 180-second budget each.
Successful checkpoints are cached by canonical route content, prepareUntil,
CLI output-tree bytes (including Core/Media DLLs), game-tree bytes and trace options.
Each Player receives a private copy. Failed/incomplete/corrupt entries are not reused.
On the validation machine, budget roughly 10-15 minutes cold and 4-6 minutes hot
for all 18 sample scenarios; other workloads affect wall time. These estimates
are independent of the timeout limits. Measured defaults: 718 seconds cold,
317 seconds hot, both 18/18 passed. See docs/research/playthrough.md for evidence.
.PARAMETER Player
Player executable. Defaults to the worktree's Debug build.
.PARAMETER Cli
Explicit CLI executable. By default, prefer Release only when corresponding
EXE/DLL outputs (including Core/Media) are at least as new as Debug; otherwise use Debug.
.PARAMETER SampleGame
Sample game file or directory. Defaults to LM_SAMPLE_GAME.
.PARAMETER OfficialDirectory
Official resource directory containing mes-control/runimage. Defaults to LM_OFFICIAL_DIR.
.PARAMETER OutputDirectory
Required evidence directory. Keep it under the workspace tmp directory.
.PARAMETER Filter
Scenario filename wildcard, without .json. Defaults to * (all 18 scenarios).
.PARAMETER WallSeconds
Wall-clock limit per Player phase, default 180. Does not limit route preparation.
.PARAMETER PrepareWallSeconds
Wall-clock limit per CLI route preparation, default 1800. An outer watchdog adds 15 seconds.
.PARAMETER PrepareConcurrency
Maximum simultaneous CLI preparations, default 2. Use 1 on memory-constrained machines.
.PARAMETER CacheDirectory
Defaults to workspace tmp/p6-play/scenario-cache-v1, outside the worktree.
Content is rehashed on every run; timestamps alone never authorize a cache hit.
.PARAMETER ForcePrepare
Ignore cache hits, replay every required route and publish fresh cache generations.
.PARAMETER Coverage
Include coverage in Player reports. CLI preparation always records coverage.
.EXAMPLE
pwsh -NoProfile -File build/run-scenarios.ps1 -OutputDirectory D:\workspace\tmp\scenarios
.EXAMPLE
./build/run-scenarios.ps1 -OutputDirectory D:\workspace\tmp\fresh -ForcePrepare -PrepareConcurrency 2
#>
[CmdletBinding()]
param(
    [string] $Player = (Join-Path $PSScriptRoot '../src/LiveMaker.Player/bin/Debug/net10.0/LiveMaker.Player.exe'),
    [string] $Cli,
    [string] $SampleGame = $env:LM_SAMPLE_GAME,
    [string] $OfficialDirectory = $env:LM_OFFICIAL_DIR,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [string] $Filter = '*',
    [ValidateRange(1, 86400)] [int] $WallSeconds = 180,
    [ValidateRange(1, 86400)] [int] $PrepareWallSeconds = 1800,
    [ValidateRange(1, 16)] [int] $PrepareConcurrency = 2,
    [string] $CacheDirectory,
    [switch] $ForcePrepare,
    [switch] $Coverage
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
. (Join-Path $PSScriptRoot 'scenario-preparation.ps1')
$suiteWatch = [Diagnostics.Stopwatch]::StartNew()
$Player = [IO.Path]::GetFullPath($Player)
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (!(Test-Path -LiteralPath $Player -PathType Leaf)) { throw "Missing Player: $Player" }
if (!$CacheDirectory) { $CacheDirectory = Get-ScenarioDefaultCacheDirectory ([IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))) }
$CacheDirectory = [IO.Path]::GetFullPath($CacheDirectory)
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$scenarios = @(Get-ChildItem (Join-Path $PSScriptRoot 'scenarios') -Filter "$Filter.json" | Sort-Object Name)
if (!$scenarios.Count) { throw 'No matching scenarios.' }
$jobs = @($scenarios | ForEach-Object {
    $scenario = $_
    $game = if ($scenario.Name.StartsWith('sample-', [StringComparison]::Ordinal)) { $SampleGame }
        elseif ($OfficialDirectory) { Join-Path $OfficialDirectory 'mes-control/runimage' } else { $null }
    if (!$game -or !(Test-Path -LiteralPath $game)) { throw "Missing game for $($scenario.Name)." }
    $directory = Join-Path $OutputDirectory $scenario.BaseName
    New-Item -ItemType Directory -Force $directory | Out-Null
    [pscustomobject]@{ Name = $scenario.BaseName; Scenario = $scenario.FullName; Game = [IO.Path]::GetFullPath($game);
        Directory = $directory; SaveDirectory = (Join-Path $directory ('saves-' + [guid]::NewGuid().ToString('N')));
        Document = (Get-Content -LiteralPath $scenario.FullName -Raw -Encoding utf8 | ConvertFrom-Json);
        Cli = $null; Route = $null; Input = $null; Key = $null; Preparation = $null }
})
$prepared = @($jobs | Where-Object { $_.Document.prepareRoute })
$prepareWatch = [Diagnostics.Stopwatch]::StartNew()
if ($prepared.Count) {
    $Cli = Resolve-ScenarioCli $Cli (Join-Path $PSScriptRoot '../src/LiveMaker.Cli/bin/Debug/net10.0/lmplayer.exe') `
        (Join-Path $PSScriptRoot '../src/LiveMaker.Cli/bin/Release/net10.0/lmplayer.exe')
    $cliHash = Get-ScenarioCliIdentity $Cli
    $games = @{}
    Write-Host "CLI: $Cli"
    foreach ($job in $prepared) {
        $route = [IO.Path]::GetFullPath((Join-Path (Split-Path $job.Scenario) $job.Document.prepareRoute))
        if ($job.Document.prepareVariant) {
            $generated = Join-Path $job.Directory 'routes'
            & (Join-Path $PSScriptRoot 'new-sample-routes.ps1') -BaseRoute $route -OutputDirectory $generated
            $route = Join-Path $generated ("sample-$($job.Document.prepareVariant).json")
        }
        $snapshot = Join-Path $job.Directory 'input-route.json'
        Copy-Item -LiteralPath $route -Destination $snapshot
        if (!$games.ContainsKey($job.Game)) { $games[$job.Game] = Get-ScenarioGameIdentity $job.Game }
        $job.Cli = $Cli
        $job.Route = $snapshot
        $job.Input = Get-ScenarioPreparationInput $snapshot $job.Document.prepareUntil $cliHash $games[$job.Game]
        $job.Key = Get-ScenarioObjectHash $job.Input
    }
    Invoke-ScenarioPreparations $prepared $PrepareConcurrency $PrepareWallSeconds $CacheDirectory $OutputDirectory -ForcePrepare:$ForcePrepare
}
$prepareWatch.Stop()
$playerWatch = [Diagnostics.Stopwatch]::StartNew()
$results = foreach ($job in $jobs) {
    if ($job.Preparation -and ($job.Preparation.ExitCode -ne 0 -or $job.Preparation.Watchdog)) {
        [pscustomobject]@{ Scenario = $job.Name; ExitCode = 1; Watchdog = $job.Preparation.Watchdog; WallMs = 0;
            Preparation = $job.Preparation; Report = $job.Preparation.Report; Phases = @() }
        continue
    }
    $phases = @($job.Document) + @($job.Document.restarts | Where-Object { $null -ne $_ })
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $phaseResults = @(for ($index = 0; $index -lt $phases.Count; $index++) {
        $phaseDirectory = if ($index -eq 0) { $job.Directory } else { Join-Path $job.Directory "restart-$index" }
        New-Item -ItemType Directory -Force $phaseDirectory | Out-Null
        $scenarioPath = $job.Scenario
        if ($index -gt 0) {
            $scenarioPath = Join-Path $phaseDirectory 'scenario.json'
            $phases[$index] | ConvertTo-Json -Depth 40 | Set-Content -LiteralPath $scenarioPath -Encoding utf8
        }
        $virtualTimeout = if ($phases[$index].timeoutMs) { [long]$phases[$index].timeoutMs } else { 600000L }
        $arguments = @($job.Game, '--scenario', $scenarioPath, '--captures', $phaseDirectory, '--report', (Join-Path $phaseDirectory 'result.json'),
            '--log', (Join-Path $phaseDirectory 'player.log'), '--save-dir', $job.SaveDirectory,
            '--timeout-ms', $virtualTimeout.ToString([Globalization.CultureInfo]::InvariantCulture),
            '--wall-timeout-ms', ($WallSeconds * 1000).ToString([Globalization.CultureInfo]::InvariantCulture))
        if ($Coverage) { $arguments += '--coverage' }
        $run = Start-ScenarioProcess $Player $arguments $phaseDirectory $OutputDirectory
        $timeout = !$run.Process.WaitForExit(($WallSeconds + 15) * 1000)
        $result = Complete-ScenarioProcess $run $timeout (Join-Path $phaseDirectory 'stdout.txt') (Join-Path $phaseDirectory 'stderr.txt')
        [pscustomobject]@{ Phase = $index; ExitCode = $result.ExitCode; Watchdog = $result.Watchdog; Report = (Join-Path $phaseDirectory 'result.json') }
        if ($timeout -or $result.ExitCode -ne 0) { break }
    })
    $failed = @($phaseResults | Where-Object { $_.ExitCode -ne 0 -or $_.Watchdog })
    Write-Host "player END $($job.Name) failed=$($failed.Count) wallMs=$($watch.ElapsedMilliseconds)"
    [pscustomobject]@{ Scenario = $job.Name; ExitCode = $(if ($failed.Count) { 1 } else { 0 }); Watchdog = $phaseResults.Watchdog -contains $true;
        WallMs = $watch.ElapsedMilliseconds; Preparation = $job.Preparation; Report = (Join-Path $job.Directory 'result.json'); Phases = $phaseResults }
}
$playerWatch.Stop()
$summary = Join-Path $OutputDirectory 'suite.json'
$previous = if ($Filter -ne '*' -and (Test-Path -LiteralPath $summary)) { @(Get-Content -LiteralPath $summary -Raw -Encoding utf8 | ConvertFrom-Json) } else { @() }
$names = @($results | ForEach-Object { $_.Scenario })
@(@($previous | Where-Object { $_.Scenario -notin $names }) + @($results)) | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $summary -Encoding utf8
$timing = [ordered]@{ TotalWallMs = $suiteWatch.ElapsedMilliseconds; PreparationWallMs = $prepareWatch.ElapsedMilliseconds;
    PlayerWallMs = $playerWatch.ElapsedMilliseconds; Scenarios = $jobs.Count; Cli = $Cli; CliHash = $cliHash;
    PrepareWallSeconds = $PrepareWallSeconds; PlayerWallSeconds = $WallSeconds; PrepareConcurrency = $PrepareConcurrency;
    CacheDirectory = $CacheDirectory; CacheHits = @($prepared | Where-Object { $_.Preparation.Mode -eq 'hit' }).Count;
    Generated = @($prepared | Where-Object { $_.Preparation.Mode -eq 'generated' }).Count; ForcePrepare = [bool]$ForcePrepare }
$timing | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'timing.json') -Encoding utf8
$results | Select-Object Scenario, ExitCode, Watchdog, WallMs | Format-Table
Write-Host "suite wallMs=$($timing.TotalWallMs) prepareMs=$($timing.PreparationWallMs) playerMs=$($timing.PlayerWallMs) cacheHits=$($timing.CacheHits)"
if (@($results | Where-Object { $_.ExitCode -ne 0 -or $_.Watchdog }).Count -gt 0) { exit 1 }
exit 0
