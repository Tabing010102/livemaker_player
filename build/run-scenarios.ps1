param(
    [string] $Player = (Join-Path $PSScriptRoot '../src/LiveMaker.Player/bin/Debug/net10.0/LiveMaker.Player.exe'),
    [string] $Cli = (Join-Path $PSScriptRoot '../src/LiveMaker.Cli/bin/Debug/net10.0/lmplayer.exe'),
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
    $saveDirectory = Join-Path $directory ('saves-' + [guid]::NewGuid().ToString('N'))
    $document = Get-Content $scenario.FullName -Raw -Encoding utf8 | ConvertFrom-Json
    if ($document.prepareRoute) {
        $route = [IO.Path]::GetFullPath((Join-Path $scenario.DirectoryName $document.prepareRoute))
        if ($document.prepareVariant) {
            $generated = Join-Path $directory 'routes'
            & (Join-Path $PSScriptRoot 'new-sample-routes.ps1') -BaseRoute $route -OutputDirectory $generated
            $route = Join-Path $generated ("sample-$($document.prepareVariant).json")
        }
        $prepareArgs = @('trace', $game, '--fresh', '--route', $route, '--fast', '--quiet-pages', '--steps', '100000000',
            '--time-ms', '36000000', '--wall-seconds', $WallSeconds, '--save-dir', $saveDirectory, '--coverage', (Join-Path $directory 'prepare.json'))
        if ($document.prepareUntil) { $prepareArgs += @('--route-until', $document.prepareUntil) }
        & $Cli @prepareArgs *> (Join-Path $directory 'prepare.log')
        if ($LASTEXITCODE -ne 0) {
            [ordered]@{ Scenario = $scenario.BaseName; ExitCode = 1; Watchdog = $false; WallMs = 0; Report = (Join-Path $directory 'prepare.json'); Phases = @() }
            continue
        }
    }
    $phases = @($document) + @($document.restarts | Where-Object { $null -ne $_ })
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $phaseResults = for ($index = 0; $index -lt $phases.Count; $index++) {
        $phaseDirectory = if ($index -eq 0) { $directory } else { Join-Path $directory "restart-$index" }
        New-Item -ItemType Directory -Force $phaseDirectory | Out-Null
        $scenarioPath = $scenario.FullName
        if ($index -gt 0) {
            $scenarioPath = Join-Path $phaseDirectory 'scenario.json'
            $phases[$index] | ConvertTo-Json -Depth 40 | Set-Content $scenarioPath -Encoding utf8
        }
        $start = [Diagnostics.ProcessStartInfo]::new($Player)
        $start.WorkingDirectory = $phaseDirectory
        $start.UseShellExecute = $false
        $start.CreateNoWindow = $true
        $start.RedirectStandardOutput = $true
        $start.RedirectStandardError = $true
        $start.Environment['DOTNET_BUNDLE_EXTRACT_BASE_DIR'] = Join-Path $OutputDirectory 'bundle-cache'
        $start.Environment['TEMP'] = $OutputDirectory
        $start.Environment['TMP'] = $OutputDirectory
        $virtualTimeout = if ($phases[$index].timeoutMs) { [long]$phases[$index].timeoutMs } else { 600000L }
        foreach ($argument in @($game, '--scenario', $scenarioPath, '--captures', $phaseDirectory, '--report', (Join-Path $phaseDirectory 'result.json'),
            '--log', (Join-Path $phaseDirectory 'player.log'), '--save-dir', $saveDirectory,
            '--timeout-ms', $virtualTimeout.ToString([Globalization.CultureInfo]::InvariantCulture),
            '--wall-timeout-ms', ($WallSeconds * 1000).ToString([Globalization.CultureInfo]::InvariantCulture))) { $start.ArgumentList.Add($argument) }
        if ($Coverage) { $start.ArgumentList.Add('--coverage') }
        $process = [Diagnostics.Process]::Start($start)
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        try {
            $timeout = !$process.WaitForExit(($WallSeconds + 15) * 1000)
            if ($timeout) { $process.Kill($true); $process.WaitForExit() }
            [IO.File]::WriteAllText((Join-Path $phaseDirectory 'stdout.txt'), $stdout.GetAwaiter().GetResult())
            [IO.File]::WriteAllText((Join-Path $phaseDirectory 'stderr.txt'), $stderr.GetAwaiter().GetResult())
            [ordered]@{ Phase = $index; ExitCode = $process.ExitCode; Watchdog = $timeout; Report = (Join-Path $phaseDirectory 'result.json') }
            if ($timeout -or $process.ExitCode -ne 0) { break }
        } finally { $process.Dispose() }
    }
    $failed = @($phaseResults | Where-Object { $_.ExitCode -ne 0 -or $_.Watchdog })
    [ordered]@{ Scenario = $scenario.BaseName; ExitCode = $(if ($failed.Count) { 1 } else { 0 }); Watchdog = $phaseResults.Watchdog -contains $true;
        WallMs = $watch.ElapsedMilliseconds; Report = (Join-Path $directory 'result.json'); Phases = @($phaseResults) }
}
$summary = Join-Path $OutputDirectory 'suite.json'
$previous = if ($Filter -ne '*' -and (Test-Path $summary)) { @(Get-Content $summary -Raw -Encoding utf8 | ConvertFrom-Json) } else { @() }
$names = @($results | ForEach-Object { $_.Scenario })
@(@($previous | Where-Object { $_.Scenario -notin $names }) + @($results)) | ConvertTo-Json -Depth 8 | Set-Content $summary -Encoding utf8
$results
if (@($results | Where-Object { $_.ExitCode -ne 0 -or $_.Watchdog }).Count -gt 0) { exit 1 }
exit 0
