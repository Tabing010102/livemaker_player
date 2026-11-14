param(
    [string] $Cli = (Join-Path $PSScriptRoot '../src/LiveMaker.Cli/bin/Release/net10.0/lmplayer.exe'),
    [string] $SampleGame = $env:LM_SAMPLE_GAME,
    [string] $OfficialDirectory = $env:LM_OFFICIAL_DIR,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [string] $Filter = 'official-*',
    [string] $RoutesDirectory = (Join-Path $PSScriptRoot 'routes'),
    [int] $WallSeconds = 300,
    [long] $Steps = 100000000
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$Cli = [IO.Path]::GetFullPath($Cli)
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$results = foreach ($route in Get-ChildItem $RoutesDirectory -Filter "$Filter.json" | Sort-Object Name) {
    $game = if ($route.Name.StartsWith('sample-', [StringComparison]::Ordinal)) { $SampleGame } else { Join-Path $OfficialDirectory 'mes-control/runimage' }
    if (!$game -or !(Test-Path $game)) { throw "Missing resource environment variable for $($route.Name)." }
    $run = Join-Path $OutputDirectory ($route.BaseName + '-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory $run | Out-Null
    Copy-Item $route.FullName (Join-Path $run 'input-route.json')
    $watch = [Diagnostics.Stopwatch]::StartNew()
    & $Cli trace $game --fresh --route $route.FullName --fast --quiet-pages --steps $Steps --time-ms 36000000 `
        --wall-seconds $WallSeconds --coverage (Join-Path $run 'coverage.json') --route-report (Join-Path $run 'route.json') `
        --save-dir (Join-Path $run 'saves') *> (Join-Path $run 'trace.log')
    $code = $LASTEXITCODE
    $report = if (Test-Path (Join-Path $run 'coverage.json')) { Get-Content (Join-Path $run 'coverage.json') -Raw -Encoding utf8 | ConvertFrom-Json } else { $null }
    $missing = @($report.Unimplemented | Where-Object Kind -in @('cmd', 'func', 'event'))
    $passed = $code -eq 0 -and $report.Route.Completed -and !$report.Errors.Count -and !$missing.Count
    $required = switch ($route.BaseName) {
        'official-short' { @('00000048.lsb@39:5') }
        'official-long' { @('00000048.lsb@39:5', '00000048.lsb@43:55') }
        'sample-normal' { @('000030CF.lsb@444:9') }
        'sample-true' { @('000030CF.lsb@399:0') }
        'sample-corrupt' { @('000030CF.lsb@594:0') }
        'sample-sacrifice' { @('000030CF.lsb@773:21') }
        default { @() }
    }
    foreach ($page in $required) { if (!$report.Coverage.PageSegments.Executed.$page) { $passed = $false } }
    $finalWatches = if ($report.Route.Events.Count) { $report.Route.Events[-1].Watches } else { $null }
    $flag = switch ($route.BaseName) {
        'sample-normal' { 'シーン回想A[50]' }
        'sample-true' { 'シーン回想A[51]' }
        'sample-corrupt' { 'シーン回想A[52]' }
        'sample-sacrifice' { 'シーン回想A[53]' }
    }
    if ($flag -and [double]$finalWatches.$flag -lt 1) { $passed = $false }
    [ordered]@{ Route = $route.BaseName; Passed = $passed; ExitCode = $code; WallMs = $watch.ElapsedMilliseconds;
        Instructions = $report.Instructions; VirtualTimeMs = $report.VirtualTimeMs; UpdateSeconds = $report.ElapsedSeconds;
        Pages = $report.Coverage.PageSegments.Covered; DisplayedPages = $report.DisplayedPages;
        Errors = @($report.Errors).Count; Unimplemented = @($missing).Count;
        ResourceDiagnostics = @($report.Unimplemented | Where-Object Kind -eq 'resource');
        FinalWatches = $finalWatches;
        RequiredPages = @($required); Report = (Join-Path $run 'coverage.json') }
}
if (!$results) { throw 'No matching routes.' }
$results | ConvertTo-Json -Depth 8 | Set-Content (Join-Path $OutputDirectory 'suite.json') -Encoding utf8
$results
if (@($results | Where-Object { !$_.Passed }).Count) { exit 1 }
