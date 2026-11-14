param(
    [string] $Player = (Join-Path $PSScriptRoot '../src/LiveMaker.Player/bin/Debug/net10.0/LiveMaker.Player.exe'),
    [string] $SampleGame = $env:LM_SAMPLE_GAME,
    [string] $OfficialDirectory = $env:LM_OFFICIAL_DIR,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [string] $Filter = '*',
    [int] $WallSeconds = 180,
    [switch] $Coverage
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$Player = [IO.Path]::GetFullPath($Player)
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$results = foreach ($scenario in Get-ChildItem (Join-Path $PSScriptRoot 'scenarios') -Filter "$Filter.json" | Sort-Object Name) {
    $game = if ($scenario.Name.StartsWith('sample-', [StringComparison]::Ordinal)) { $SampleGame } else { Join-Path $OfficialDirectory 'mes-control/runimage' }
    if (!$game -or !(Test-Path $game)) { throw "Missing game for $($scenario.Name)." }
    $directory = Join-Path $OutputDirectory $scenario.BaseName
    New-Item -ItemType Directory -Force $directory | Out-Null
    $start = [Diagnostics.ProcessStartInfo]::new($Player)
    $start.WorkingDirectory = $directory
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.Environment['DOTNET_BUNDLE_EXTRACT_BASE_DIR'] = Join-Path $OutputDirectory 'bundle-cache'
    $start.Environment['TEMP'] = $OutputDirectory
    $start.Environment['TMP'] = $OutputDirectory
    foreach ($argument in @($game, '--scenario', $scenario.FullName, '--captures', $directory, '--report', (Join-Path $directory 'result.json'),
        '--log', (Join-Path $directory 'player.log'), '--save-dir', (Join-Path $directory ('saves-' + [guid]::NewGuid().ToString('N'))),
        '--timeout-ms', '600000', '--wall-timeout-ms', ($WallSeconds * 1000).ToString([Globalization.CultureInfo]::InvariantCulture))) { $start.ArgumentList.Add($argument) }
    if ($Coverage) { $start.ArgumentList.Add('--coverage') }
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $process = [Diagnostics.Process]::Start($start)
    $timeout = !$process.WaitForExit(($WallSeconds + 15) * 1000)
    if ($timeout) { $process.Kill($true); $process.WaitForExit() }
    $result = [ordered]@{ Scenario = $scenario.BaseName; ExitCode = $process.ExitCode; Watchdog = $timeout; WallMs = $watch.ElapsedMilliseconds; Report = (Join-Path $directory 'result.json') }
    $process.Dispose()
    $result
}
$summary = Join-Path $OutputDirectory 'suite.json'
$previous = if ($Filter -ne '*' -and (Test-Path $summary)) { @(Get-Content $summary -Raw -Encoding utf8 | ConvertFrom-Json) } else { @() }
$names = @($results | ForEach-Object { $_.Scenario })
@(@($previous | Where-Object { $_.Scenario -notin $names }) + @($results)) | ConvertTo-Json -Depth 5 | Set-Content $summary -Encoding utf8
$results
if (@($results | Where-Object { $_.ExitCode -ne 0 -or $_.Watchdog }).Count -gt 0) { exit 1 }
exit 0
