param(
    [Parameter(Mandatory)] [string] $Player,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [Parameter(Mandatory)] [string] $SampleGame,
    [Parameter(Mandatory)] [string] $OfficialDirectory,
    [Parameter(Mandatory)] [string] $CheckpointDirectory,
    [Parameter(Mandatory)] [string] $SoundFont,
    [int] $Seconds = 900,
    [string[]] $ExtraArguments = @()
)
$ErrorActionPreference = 'Stop'
$Player = [IO.Path]::GetFullPath($Player)
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$runs = foreach ($name in 'sample-start','sample-deep','mes-control') {
    $directory = Join-Path $OutputDirectory $name
    $saves = Join-Path $directory 'saves'
    New-Item -ItemType Directory -Force $saves | Out-Null
    if ($name -eq 'sample-deep') { Copy-Item (Join-Path $CheckpointDirectory '*') $saves -Recurse -Force }
    $game = if ($name -eq 'mes-control') { Join-Path $OfficialDirectory 'mes-control/runimage' } else { $SampleGame }
    $start = [Diagnostics.ProcessStartInfo]::new($Player)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.WorkingDirectory = $directory
    $start.Environment['TEMP'] = $directory
    $start.Environment['TMP'] = $directory
    $start.Environment['DOTNET_BUNDLE_EXTRACT_BASE_DIR'] = Join-Path $OutputDirectory 'bundle'
    $arguments = @($game, '--hidden', '--auto-click', '--click-ms', '160', '--auto-click-after-ms', '3000',
        '--soundfont', $SoundFont, '--save-dir', $saves, '--timeout-ms', ($Seconds * 1000).ToString(),
        '--wall-timeout-ms', (($Seconds + 30) * 1000).ToString(), '--perf-log', (Join-Path $directory 'perf.jsonl'),
        '--report', (Join-Path $directory 'result.json'), '--log', (Join-Path $directory 'player.log'))
    if ($name -eq 'sample-deep') { $arguments += @('--load-slot', '2') }
    $arguments += $ExtraArguments
    foreach ($argument in $arguments) { $start.ArgumentList.Add($argument) }
    $arguments | ConvertTo-Json | Set-Content (Join-Path $directory 'arguments.json') -Encoding utf8
    [pscustomobject]@{ Name = $name; Process = [Diagnostics.Process]::Start($start); Watch = [Diagnostics.Stopwatch]::StartNew(); Directory = $directory }
}
$results = foreach ($run in $runs) {
    $remaining = [Math]::Max(1, ($Seconds + 60) * 1000 - $run.Watch.ElapsedMilliseconds)
    $watchdog = !$run.Process.WaitForExit([int]$remaining)
    if ($watchdog) { $run.Process.Kill($true); $run.Process.WaitForExit() }
    [ordered]@{ Name = $run.Name; ExitCode = $run.Process.ExitCode; WallMs = $run.Watch.ElapsedMilliseconds; Watchdog = $watchdog; Directory = $run.Directory }
    $run.Process.Dispose()
}
$results | ConvertTo-Json | Set-Content (Join-Path $OutputDirectory 'suite.json') -Encoding utf8
$results
if (@($results | Where-Object { $_.Watchdog -or $_.ExitCode -ne 0 }).Count) { exit 1 }
exit 0
