param(
    [Parameter(Mandatory)] [string] $PublishDirectory,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [string] $Game = $env:LM_SAMPLE_GAME,
    [int] $Runs = 2
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
if (!$Game -or !(Test-Path $Game)) { throw 'Specify -Game or LM_SAMPLE_GAME.' }
$PublishDirectory = [IO.Path]::GetFullPath($PublishDirectory)
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$clean = Join-Path $OutputDirectory 'clean'
New-Item -ItemType Directory -Force $clean | Out-Null
Copy-Item (Join-Path $PublishDirectory 'LiveMaker.Player/LiveMaker.Player.exe') $clean
Copy-Item (Join-Path $PublishDirectory 'LiveMaker.Player/raylib.dll') $clean
Copy-Item (Join-Path $PublishDirectory 'LiveMaker.Cli/lmplayer.exe') $clean
function Invoke-CleanProcess([string] $File, [string[]] $Arguments, [string] $Name, [int] $ExpectedExit = 0) {
    $start = [Diagnostics.ProcessStartInfo]::new((Join-Path $clean $File))
    $start.WorkingDirectory = $clean
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.Environment['PATH'] = "$env:SystemRoot\System32;$env:SystemRoot"
    $start.Environment['DOTNET_ROOT'] = Join-Path $OutputDirectory 'no-dotnet'
    $start.Environment['DOTNET_ROOT_X64'] = $start.Environment['DOTNET_ROOT']
    $start.Environment['DOTNET_MULTILEVEL_LOOKUP'] = '0'
    $start.Environment['LM_DATA_DIR'] = $OutputDirectory
    $start.Environment['DOTNET_BUNDLE_EXTRACT_BASE_DIR'] = $extractProbe
    $start.Environment['TEMP'] = $OutputDirectory
    $start.Environment['TMP'] = $OutputDirectory
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $p = [Diagnostics.Process]::Start($start)
    $stdout = $p.StandardOutput.ReadToEndAsync(); $stderr = $p.StandardError.ReadToEndAsync()
    if (!$p.WaitForExit(120000)) { $p.Kill($true); throw "Timeout: $Name" }
    $stdout.GetAwaiter().GetResult() | Set-Content (Join-Path $OutputDirectory "$Name.stdout.log") -Encoding utf8
    $stderr.GetAwaiter().GetResult() | Set-Content (Join-Path $OutputDirectory "$Name.stderr.log") -Encoding utf8
    if ($p.ExitCode -ne $ExpectedExit) { throw "$Name exited $($p.ExitCode), expected $ExpectedExit." }
    $p.Dispose()
    return $watch.Elapsed.TotalMilliseconds
}
$extractProbe = Join-Path $OutputDirectory ('bundle-probe-' + [guid]::NewGuid().ToString('N'))
$cliTime = Invoke-CleanProcess 'lmplayer.exe' @('help') 'cli-help'
$help = Get-Content (Join-Path $OutputDirectory 'cli-help.stdout.log') -Raw
if (!$help.Contains('dump-lsb', [StringComparison]::Ordinal) -or !$help.Contains('trace', [StringComparison]::Ordinal)) { throw 'CLI command discovery failed.' }
$binary = [IO.File]::ReadAllBytes((Join-Path $clean 'LiveMaker.Player.exe'))
$pe = [BitConverter]::ToInt32($binary, 0x3c)
if ([BitConverter]::ToUInt16($binary, $pe + 24 + 68) -ne 2) { throw 'Player is not a Windows GUI executable.' }
if (![Text.Encoding]::UTF8.GetString($binary).Contains('PerMonitorV2', [StringComparison]::Ordinal)) { throw 'DPI manifest was not embedded.' }
$errorLog = Join-Path $OutputDirectory 'expected-error.log'
$null = Invoke-CleanProcess 'LiveMaker.Player.exe' @((Join-Path $OutputDirectory 'absent-game.exe'), '--hidden', '--log', $errorLog) 'expected-error' 1
if ((Get-Item $errorLog).Length -lt 20) { throw 'GUI error diagnostics were not written.' }
$results = for ($i = 1; $i -le $Runs; $i++) {
    $directory = Join-Path $OutputDirectory "run-$i"
    New-Item -ItemType Directory -Force $directory | Out-Null
    $elapsed = Invoke-CleanProcess 'LiveMaker.Player.exe' @($Game, '--hidden', '--virtual-time', '--auto-click', '--no-audio',
        '--stop-after-pages', '3', '--timeout-ms', '60000', '--wall-timeout-ms', '110000', '--captures', $directory,
        '--report', (Join-Path $directory 'result.json'), '--log', (Join-Path $directory 'player.log'), '--save-dir', (Join-Path $directory 'saves')) "player-$i"
    $r = Get-Content (Join-Path $directory 'result.json') -Raw -Encoding utf8 | ConvertFrom-Json
    $dialogue = @($r.captures | Where-Object kind -eq 'page')[1]
    if ($r.errors.Count -ne 0 -or !$dialogue.text.Contains('用意はよろしいですか', [StringComparison]::Ordinal) -or $dialogue.textPixels -le 100 -or !(Test-Path $dialogue.path)) { throw 'First dialogue smoke failed.' }
    [ordered]@{ Run = $i; ProcessMs = $elapsed; StartupMs = $r.startupMs; GameMs = $r.timeMs; Screenshot = $dialogue.path; TextPixels = $dialogue.textPixels; Title = $r.title }
}
if (Test-Path -LiteralPath $extractProbe) { throw "Unexpected .NET bundle extraction: $extractProbe" }
[ordered]@{ CliStartupMs = $cliTime; Runs = @($results); BundledNativeFiles = @() } |
    ConvertTo-Json -Depth 8 | Set-Content (Join-Path $OutputDirectory 'smoke.json') -Encoding utf8
$results
exit 0
