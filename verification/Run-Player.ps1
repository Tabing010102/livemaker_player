param(
    [Parameter(Mandatory)][string]$Kit,
    [Parameter(Mandatory)][string]$Output,
    [string]$Configuration = 'Debug',
    [string]$SoundFont = $env:LM_SOUNDFONT
)
$ErrorActionPreference = 'Stop'
$Kit = [IO.Path]::GetFullPath($Kit)
$Output = [IO.Path]::GetFullPath($Output)
if ((Test-Path $Output) -and (Get-ChildItem -Force $Output)) { throw "Output must be empty: $Output" }
New-Item -ItemType Directory -Force $Output | Out-Null
function Invoke-Player {
    $previousData = $env:LM_DATA_DIR
    try { $env:LM_DATA_DIR = $Output; & dotnet @args }
    finally { $env:LM_DATA_DIR = $previousData }
}
$repo = Split-Path $PSScriptRoot
$player = Join-Path $repo "src/LiveMaker.Player/bin/$Configuration/net10.0/LiveMaker.Player.dll"
$cli = Join-Path $repo "src/LiveMaker.Cli/bin/$Configuration/net10.0/lmplayer.dll"
$captureTimes = ((1..150 | ForEach-Object { $_ * 250 }) -join ',')
$arguments = @($player, (Join-Path $Kit 'loose'), '--hidden', '--virtual-time', '--auto-click', '--click-interval-ms', '160',
    '--frame-ms', '16', '--timeout-ms', '180000', '--wall-timeout-ms', '180000', '--save-dir', (Join-Path $Output 'player'),
    '--captures', (Join-Path $Output 'player/captures'), '--capture-at-ms', $captureTimes,
    '--log', (Join-Path $Output 'player-runtime.log'), '--report', (Join-Path $Output 'player-report.json'),
    '--coverage')
if ($SoundFont) { $arguments += @('--soundfont', $SoundFont) }
Invoke-Player @arguments > (Join-Path $Output 'player.log') 2>&1
if ($LASTEXITCODE -ne 0) { throw 'Player failed; see player.log' }
& dotnet $cli trace (Join-Path $Kit 'loose') --script automatic.lsb --steps 100000 --time-ms 180000 --save-dir (Join-Path $Output 'trace') --coverage (Join-Path $Output 'trace-coverage.json') > (Join-Path $Output 'trace.log') 2>&1
if ($LASTEXITCODE -ne 0) { throw 'Trace failed; see trace.log' }
Copy-Item (Join-Path $Kit 'kit-manifest.json') $Output
# Completeness is checked even when comparing a result with itself.
& dotnet $cli verify-compare (Join-Path $Output 'player') (Join-Path $Output 'player') --kit $Kit --output (Join-Path $Output 'completeness') > (Join-Path $Output 'completeness.log') 2>&1
if ($LASTEXITCODE -ne 0) { throw 'Automatic suite was incomplete; see completeness/report.md' }
foreach ($case in @(
    @{ Name = 'repeat-selection'; Game = (Join-Path $Kit 'loose') },
    @{ Name = 'host-controls'; Game = (Join-Path $Kit 'loose') },
    @{ Name = 'movie-missing'; Game = (Join-Path $Kit 'loose') },
    @{ Name = 'focus-continue'; Game = (Join-Path $Kit 'focus-continue/loose'); Scenario = 'focus-program' },
    @{ Name = 'focus-pause'; Game = (Join-Path $Kit 'focus-pause/loose'); Scenario = 'focus-program' }
)) {
    $directory = Join-Path $Output ('scenario-' + $case.Name)
    New-Item -ItemType Directory -Force $directory | Out-Null
    $scenarioName = if ($case.Scenario) { $case.Scenario } else { $case.Name }
    $scenarioArgs = @($player, $case.Game, '--scenario', (Join-Path $PSScriptRoot "scenarios/$scenarioName.json"),
        '--save-dir', (Join-Path $directory 'saves'), '--captures', (Join-Path $directory 'captures'),
        '--report', (Join-Path $directory 'report.json'), '--log', (Join-Path $directory 'player.log'), '--coverage',
        '--frame-ms', '16', '--timeout-ms', '180000', '--wall-timeout-ms', '120000')
    if ($SoundFont) { $scenarioArgs += @('--soundfont', $SoundFont) }
    Invoke-Player @scenarioArgs > (Join-Path $directory 'console.log') 2>&1
    if ($LASTEXITCODE -ne 0) { throw "Scenario failed: $scenarioName (see $directory/report.json)" }
}
foreach ($mode in 'interop', 'cold', 'warm') {
    $directory = Join-Path $Output $(if ($mode -eq 'interop') { 'interop-from-player' } else { "transient-$mode" })
    $slot = if ($mode -eq 'interop') { 24 } else { 30 }
    New-Item -ItemType Directory -Force (Join-Path $directory 'saves') | Out-Null
    Copy-Item (Join-Path $Output 'player/save.dat') (Join-Path $directory 'saves/save.dat')
    $loadArgs = @($player, (Join-Path $Kit 'loose'), '--save-dir', (Join-Path $directory 'saves'),
        '--captures', (Join-Path $directory 'captures'), '--report', (Join-Path $directory 'report.json'),
        '--log', (Join-Path $directory 'player.log'), '--coverage', '--timeout-ms', '15000', '--wall-timeout-ms', '120000')
    if ($mode -eq 'interop') { $loadArgs += @('--hidden', '--virtual-time', '--load-slot', '48') }
    elseif ($mode -eq 'cold') { $loadArgs += @('--hidden', '--virtual-time', '--load-slot', '29') }
    else { $loadArgs += @('--scenario', (Join-Path $PSScriptRoot 'scenarios/transient-warm.json')) }
    if ($SoundFont) { $loadArgs += @('--soundfont', $SoundFont) }
    Invoke-Player @loadArgs > (Join-Path $directory 'console.log') 2>&1
    if ($LASTEXITCODE -ne 0) { throw "$mode load failed; see $directory/report.json" }
    & dotnet $cli verify-compare (Join-Path $directory 'saves') (Join-Path $directory 'saves') --kit $Kit --slot $slot --output (Join-Path $directory 'observations') > (Join-Path $directory 'compare.log') 2>&1
    if ($LASTEXITCODE -ne 0) { throw "$mode result was incomplete." }
}
if (Test-Path (Join-Path $Kit 'official-mes-control')) {
    foreach ($name in 'official-cg', 'official-recollection', 'official-continue') {
        $directory = Join-Path $Output $name
        New-Item -ItemType Directory -Force (Join-Path $directory 'saves') | Out-Null
        Copy-Item (Join-Path $Kit 'official-mes-control/native-input/save.dat') (Join-Path $directory 'saves/save.dat')
        $officialArgs = @($player, (Join-Path $Kit 'official-mes-control/loose'), '--scenario', (Join-Path $repo "build/scenarios/$name.json"),
            '--save-dir', (Join-Path $directory 'saves'), '--captures', (Join-Path $directory 'captures'),
            '--report', (Join-Path $directory 'report.json'), '--log', (Join-Path $directory 'player.log'), '--coverage', '--timeout-ms', '180000', '--wall-timeout-ms', '180000')
        if ($SoundFont) { $officialArgs += @('--soundfont', $SoundFont) }
        Invoke-Player @officialArgs > (Join-Path $directory 'console.log') 2>&1
        if ($LASTEXITCODE -ne 0) { throw "Official scenario failed: $name" }
    }
}
Write-Output "Completed. Results: $Output"
