param(
    [Parameter(Mandatory)] [string] $Player,
    [Parameter(Mandatory)] [string] $Game,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [Parameter(Mandatory)] [string] $SoundFont,
    [int] $Runs = 3
)
$ErrorActionPreference = 'Stop'
$Player = [IO.Path]::GetFullPath($Player)
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$previousCache = $null
$results = foreach ($index in 1..$Runs) {
    $directory = Join-Path $OutputDirectory "run-$index"
    New-Item -ItemType Directory -Force $directory | Out-Null
    $saves = Join-Path $directory ('saves-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force $saves | Out-Null
    if ($previousCache -and (Test-Path $previousCache)) { Copy-Item $previousCache $saves -Recurse }
    $previousCache = Join-Path $saves 'cache'
    $start = [Diagnostics.ProcessStartInfo]::new($Player)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.WorkingDirectory = $directory
    $start.Environment['TEMP'] = $directory
    $start.Environment['TMP'] = $directory
    $start.Environment['DOTNET_BUNDLE_EXTRACT_BASE_DIR'] = Join-Path $OutputDirectory 'bundle'
    foreach ($argument in @($Game, '--hidden', '--soundfont', $SoundFont, '--timeout-ms', '20000', '--wall-timeout-ms', '40000',
        '--save-dir', $saves, '--perf-log', (Join-Path $directory 'perf.jsonl'),
        '--report', (Join-Path $directory 'result.json'), '--log', (Join-Path $directory 'player.log'))) { $start.ArgumentList.Add($argument) }
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $process = [Diagnostics.Process]::Start($start)
    $watchdog = !$process.WaitForExit(45000)
    if ($watchdog) { $process.Kill($true); $process.WaitForExit() }
    $report = Get-Content (Join-Path $directory 'result.json') -Raw -Encoding utf8 | ConvertFrom-Json
    $records = @(Get-Content (Join-Path $directory 'perf.jsonl') -Encoding utf8 | ForEach-Object { ConvertFrom-Json $_ })
    $stages = [ordered]@{}
    foreach ($record in $records | Where-Object kind -eq startup) {
        foreach ($property in $record.stagesMs.PSObject.Properties) { $stages[$property.Name] = $property.Value }
    }
    [ordered]@{ Run = $index; ExitCode = $process.ExitCode; Watchdog = $watchdog; ProcessMs = $watch.Elapsed.TotalMilliseconds;
        StartupMs = $report.startupMs; StagesMs = $stages; BundleCacheInitiallyEmpty = $index -eq 1 }
    $process.Dispose()
}
$results | ConvertTo-Json -Depth 8 | Set-Content (Join-Path $OutputDirectory 'startup.json') -Encoding utf8
$results
if (@($results | Where-Object { $_.Watchdog -or $_.ExitCode -ne 0 }).Count) { exit 1 }
exit 0
