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
$repo = Split-Path $PSScriptRoot
$player = Join-Path $repo "src/LiveMaker.Player/bin/$Configuration/net10.0/LiveMaker.Player.dll"
$cli = Join-Path $repo "src/LiveMaker.Cli/bin/$Configuration/net10.0/lmplayer.dll"
$captureTimes = ((1..150 | ForEach-Object { $_ * 250 }) -join ',')
$arguments = @($player, (Join-Path $Kit 'loose'), '--hidden', '--virtual-time', '--auto-click', '--click-ms', '160',
    '--frame-ms', '16', '--exit-ms', '180000', '--save-dir', (Join-Path $Output 'player'),
    '--capture-dir', (Join-Path $Output 'player/captures'), '--capture-times', $captureTimes,
    '--log', (Join-Path $Output 'player-runtime.log'), '--report', (Join-Path $Output 'player-report.json'))
if ($SoundFont) { $arguments += @('--soundfont', $SoundFont) }
& dotnet @arguments > (Join-Path $Output 'player.log') 2>&1
if ($LASTEXITCODE -ne 0) { throw 'Player failed; see player.log' }
& dotnet $cli trace (Join-Path $Kit 'loose') --script automatic.lsb --steps 100000 --time-ms 180000 --save-dir (Join-Path $Output 'trace') > (Join-Path $Output 'trace.log') 2>&1
if ($LASTEXITCODE -ne 0) { throw 'Trace failed; see trace.log' }
Copy-Item (Join-Path $Kit 'kit-manifest.json') $Output
# Completeness is checked even when comparing a result with itself.
& dotnet $cli verify-compare (Join-Path $Output 'player') (Join-Path $Output 'player') --kit $Kit --output (Join-Path $Output 'completeness') > (Join-Path $Output 'completeness.log') 2>&1
if ($LASTEXITCODE -ne 0) { throw 'Automatic suite was incomplete; see completeness/report.md' }
foreach ($case in @(
    @{ Name = 'repeat-selection'; Game = (Join-Path $Kit 'loose') },
    @{ Name = 'host-controls'; Game = (Join-Path $Kit 'loose') },
    @{ Name = 'focus-continue'; Game = (Join-Path $Kit 'focus-continue/loose'); Scenario = 'focus-program' },
    @{ Name = 'focus-pause'; Game = (Join-Path $Kit 'focus-pause/loose'); Scenario = 'focus-program' }
)) {
    $directory = Join-Path $Output ('scenario-' + $case.Name)
    New-Item -ItemType Directory -Force $directory | Out-Null
    $scenarioName = if ($case.Scenario) { $case.Scenario } else { $case.Name }
    $scenarioArgs = @($player, $case.Game, '--scenario', (Join-Path $PSScriptRoot "scenarios/$scenarioName.json"),
        '--save-dir', (Join-Path $directory 'saves'), '--captures', (Join-Path $directory 'captures'),
        '--report', (Join-Path $directory 'report.json'), '--log', (Join-Path $directory 'player.log'), '--frame-ms', '16', '--wall-timeout-ms', '120000')
    if ($SoundFont) { $scenarioArgs += @('--soundfont', $SoundFont) }
    & dotnet @scenarioArgs > (Join-Path $directory 'console.log') 2>&1
    if ($LASTEXITCODE -ne 0) { throw "Scenario failed: $scenarioName (see $directory/report.json)" }
}
Write-Output "Completed. Results: $Output"
