$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$cli = Join-Path $root 'src/LiveMaker.Cli/bin/Debug/net10.0/lmplayer.dll'
$fixtures = Join-Path $root 'tests/fixtures'

function Invoke-LsbCli {
    param([string[]] $Arguments, [int] $ExpectedExit = 0)
    $start = [Diagnostics.ProcessStartInfo]::new('dotnet')
    $start.ArgumentList.Add($cli)
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = [Text.Encoding]::UTF8
    $start.StandardErrorEncoding = [Text.Encoding]::UTF8
    $process = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        if ($process.ExitCode -ne $ExpectedExit) {
            throw "CLI exited $($process.ExitCode), expected ${ExpectedExit}: $($stderr.Result)"
        }
        return $stdout.Result.TrimEnd("`r", "`n")
    }
    finally { $process.Dispose() }
}

$fixture = Join-Path $fixtures 'lsb/all-commands-v117.lsb'
$hidden = Invoke-LsbCli -Arguments @('dump-lsb', $fixture, '--encoding', 'cp932')
$visible = Invoke-LsbCli -Arguments @('dump-lsb', $fixture, '--show-text', '--encoding', '932')
if ($hidden.Contains('literal', [StringComparison]::Ordinal) -or $hidden.Contains('ソ', [StringComparison]::Ordinal)) {
    throw 'Default dump exposed synthetic text.'
}
if (-not $visible.Contains('ソ', [StringComparison]::Ordinal) -or -not $visible.Contains('glyph[0]', [StringComparison]::Ordinal)) {
    throw 'Explicit text dump omitted Unicode glyphs.'
}
$synthetic = Invoke-LsbCli -Arguments @('survey', (Join-Path $fixtures 'game.exe'), '--json', '--encoding', 'cp932') |
    ConvertFrom-Json -AsHashtable
if ($synthetic.Files -ne 5 -or $synthetic.Archive.Entries -ne 5 -or $synthetic.StorageMethods.Count -eq 0) {
    throw 'Synthetic archive survey did not report archive metadata.'
}
$null = Invoke-LsbCli -Arguments @('survey') -ExpectedExit 2
$null = Invoke-LsbCli -Arguments @('survey', (Join-Path $fixtures 'missing.exe')) -ExpectedExit 1
$null = Invoke-LsbCli -Arguments @('survey', (Join-Path $fixtures 'game.exe'), '--encoding') -ExpectedExit 2
Write-Output 'Synthetic CLI checks passed: archive survey, encoding aliases, hidden text and Unicode dump.'

$sources = @()
if ($env:LM_SAMPLE_GAME) {
    $sources += (Join-Path $env:LM_SAMPLE_GAME 'Game.exe'), $env:LM_SAMPLE_GAME
}
if ($env:LM_SAMPLE_EXTRACT) { $sources += $env:LM_SAMPLE_EXTRACT }
foreach ($source in $sources) {
    $arguments = @('survey', $source, '--json', '--encoding', 'cp932')
    if ($env:LM_OFFICIAL_DIR) { $arguments += '--official-dir', $env:LM_OFFICIAL_DIR }
    $report = Invoke-LsbCli -Arguments $arguments | ConvertFrom-Json -AsHashtable
    if ($report.Files -ne 2875 -or $report.UncompressedBytes -ne 363905531 -or $report.Scripts -ne 261 -or
        $report.Commands -ne 93944 -or $report.CommandCounts.Count -ne 53 -or $report.CompiledFunctions.Count -ne 81 -or
        $report.TextIns -ne 3252 -or $report.TextPageSegments -ne 9279 -or $report.PagesWithoutPlaceholders -ne 8753 -or
        $report.PagesWithNames -ne 6461 -or $report.FoundNameKeys -ne 80) {
        throw "Unexpected sample survey counts for $source"
    }
    if ($report.Archive -and ($report.Archive.Version -ne 102 -or $report.Archive.ScrambledEntries -ne 2875 -or
        $report.StorageMethods.Encrypted -ne 2484 -or $report.StorageMethods.EncryptedZlib -ne 391)) {
        throw "Unexpected archive method counts for $source"
    }
    if ($env:LM_OFFICIAL_DIR -and @($report.OfficialEventHandlers.Values | Where-Object Count -eq 42).Count -ne 1) {
        throw 'Official template event names were not surveyed.'
    }
    Write-Output "Sample CLI survey passed: $source; files=2875, scripts=261, pages=9279, names=80."
}
