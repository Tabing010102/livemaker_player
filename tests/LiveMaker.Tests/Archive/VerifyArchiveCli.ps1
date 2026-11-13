$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$cli = Join-Path $root 'src/LiveMaker.Cli/bin/Debug/net10.0/lmplayer.dll'
$fixtures = Join-Path $root 'tests/fixtures'
$destination = Join-Path $root ('artifacts/cli-smoke-' + [Guid]::NewGuid().ToString('N'))

function Invoke-ArchiveCli {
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
        $text = ($stdout.Result + $stderr.Result).TrimEnd("`r", "`n")
        if ($process.ExitCode -ne $ExpectedExit) {
            throw "CLI exited $($process.ExitCode) instead of ${ExpectedExit}: $text"
        }
        return $text
    }
    finally {
        $process.Dispose()
    }
}

try {
    $exe = Join-Path $fixtures 'game.exe'
    $dat = Join-Path $fixtures 'game.dat'
    $info = Invoke-ArchiveCli -Arguments @('info', $exe, '--sizes', '--encoding', 'cp932')
    if ($info -notmatch 'Type: Executable' -or $info -notmatch 'Entries: 5' -or $info -notmatch 'Decoded bytes: \d+') {
        throw "Unexpected info output: $info"
    }
    $list = Invoke-ArchiveCli -Arguments @('list', $dat, '--filter', 'ゲーム*.LSB', '--encoding', '932')
    if ($list -cne 'ゲームメイン.lsb') { throw "Unexpected filtered list: $list" }
    $long = Invoke-ArchiveCli -Arguments @('list', $exe, '--filter', '*.lsb', '--compression', '--sizes')
    if ($long -notmatch 'Zlib' -or $long -notmatch 'None' -or $long -notmatch 'CRC32') {
        throw "Missing list metadata: $long"
    }
    $extract = Invoke-ArchiveCli -Arguments @('extract', $exe, $destination, '--filter', 'ゲーム*.lsb')
    if ($extract -notmatch 'Extracted 1 files') { throw "Unexpected extract result: $extract" }
    $files = @(Get-ChildItem -LiteralPath $destination -File -Recurse)
    if ($files.Count -ne 1 -or $files[0].Name -cne 'ゲームメイン.lsb') { throw 'Wrong extracted Unicode filename.' }
    $actual = (Get-FileHash -LiteralPath $files[0].FullName -Algorithm SHA256).Hash
    $expected = (Get-FileHash -LiteralPath (Join-Path $fixtures 'ゲームメイン.lsb') -Algorithm SHA256).Hash
    if ($actual -cne $expected) { throw 'Extracted bytes differ from fixture.' }
    $null = Invoke-ArchiveCli -Arguments @('extract', $exe, $destination, '--filter', 'ゲーム*.lsb') -ExpectedExit 1
    $null = Invoke-ArchiveCli -Arguments @('extract', $exe, $destination, '--filter', 'ゲーム*.lsb', '--overwrite')
    $null = Invoke-ArchiveCli -Arguments @('extract', $exe, $fixtures) -ExpectedExit 1
    $null = Invoke-ArchiveCli -Arguments @('info') -ExpectedExit 2
    $null = Invoke-ArchiveCli -Arguments @('list', $dat, '--encoding') -ExpectedExit 2
    $null = Invoke-ArchiveCli -Arguments @('info', $exe, '--volume-size', '0') -ExpectedExit 2
    $null = Invoke-ArchiveCli -Arguments @('info', (Join-Path $destination 'missing.dat')) -ExpectedExit 1
    Write-Output 'Archive CLI smoke checks passed: info, list, Unicode extraction, filtering, overwrite and error exits.'
}
finally {
    if (Test-Path -LiteralPath $destination) { Remove-Item -LiteralPath $destination -Recurse -Force }
}
