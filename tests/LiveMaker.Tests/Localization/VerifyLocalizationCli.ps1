param([string] $Configuration = 'Debug')
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$cli = Join-Path $root "src/LiveMaker.Cli/bin/$Configuration/net10.0/lmplayer.dll"
$utf8 = [Text.UTF8Encoding]::new($false, $true)
$temp = Join-Path ($env:LM_TEST_OUTPUT ?? (Join-Path $root 'tmp')) ('l10n-cli-' + [Guid]::NewGuid().ToString('N'))

function Invoke-Cli([string[]] $Arguments, [int] $ExpectedExit = 0) {
    $info = [Diagnostics.ProcessStartInfo]::new('dotnet')
    $info.WorkingDirectory = $root
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.StandardOutputEncoding = $utf8
    $info.StandardErrorEncoding = $utf8
    $info.ArgumentList.Add($cli)
    foreach ($arg in $Arguments) { $info.ArgumentList.Add($arg) }
    $process = [Diagnostics.Process]::Start($info)
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    $process.WaitForExit()
    $text = $stdout.GetAwaiter().GetResult()
    $errorText = $stderr.GetAwaiter().GetResult()
    if ($process.ExitCode -ne $ExpectedExit) { throw "Expected exit $ExpectedExit, got $($process.ExitCode): $text $errorText" }
    $process.Dispose()
    return $text
}

try {
    $source = Join-Path $temp 'source'
    $language = Join-Path $temp 'translations/zh-Hans'
    foreach ($folder in @('a', 'b')) {
        $path = Join-Path $source $folder
        [IO.Directory]::CreateDirectory($path) | Out-Null
        Copy-Item (Join-Path $root 'tests/fixtures/00000001.lsb') (Join-Path $path 'same.lsb')
    }
    $hash = (Get-FileHash (Join-Path $source 'a/same.lsb')).Hash
    if (!(Invoke-Cli @('help')).Contains('export-vntt', [StringComparison]::Ordinal)) { throw 'Missing command discovery.' }
    Invoke-Cli @('export-vntt') 2 | Out-Null
    Invoke-Cli @('export-vntt', $source, $language, '--unknown') 2 | Out-Null
    Invoke-Cli @('export-vntt', $source, $source, '--overwrite') 2 | Out-Null
    $export = Invoke-Cli @('export-vntt', $source, $language, '--encoding', '932', '--lang', 'zh-Hans', '--display-name', '简体中文', '--json') | ConvertFrom-Json
    if ($export.scripts -ne 2 -or $export.textPages -ne 2) { throw 'Incorrect synthetic export counts.' }
    $aPath = Join-Path $language 'translate/scripts/a/same.lsb.json'
    $bPath = Join-Path $language 'meta/scripts/b/same.lsb.vntt.meta.json'
    $bytes = [IO.File]::ReadAllBytes($aPath)
    if ($bytes[0] -ne 91) { throw 'Expected a BOM-free JSON array.' }
    $entries = @($utf8.GetString($bytes) | ConvertFrom-Json)
    if (!$entries[0].message.Contains('こんにちは', [StringComparison]::Ordinal)) { throw 'UTF-8 output was not decoded correctly.' }
    $identity = Invoke-Cli @('import-vntt', $source, $language, '--encoding', 'cp932', '--json') | ConvertFrom-Json
    if ($identity.accepted -ne 2 -or $identity.changed -ne 0 -or $identity.rejected -ne 0) { throw 'Identity CLI import failed.' }
    $entries[0].message = "汉𠀀`n第二行"
    [IO.File]::WriteAllText($aPath, (ConvertTo-Json -InputObject $entries -Depth 20), $utf8)
    $metadata = [IO.File]::ReadAllText($bPath, $utf8) | ConvertFrom-Json
    $metadata.entries[0].originalHash = 'bad'
    [IO.File]::WriteAllText($bPath, (ConvertTo-Json -InputObject $metadata -Depth 20), $utf8)
    $edited = Invoke-Cli @('import-vntt', $source, $language, '--overwrite', '--json') 1 | ConvertFrom-Json
    if ($edited.accepted -ne 1 -or $edited.changed -ne 1 -or $edited.rejected -ne 1) { throw 'Partial CLI import did not isolate the bad anchor.' }
    $output = Join-Path $language 'files/a/same.lsb'
    if ([Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($output), 0, 4) -ne 'LMU8') { throw 'Missing extended LSB header.' }
    $dump = Invoke-Cli @('dump-lsb', $output, '--show-text')
    if (!$dump.Contains('汉', [StringComparison]::Ordinal)) { throw 'Imported Unicode text missing.' }
    if ((Get-FileHash (Join-Path $source 'a/same.lsb')).Hash -ne $hash) { throw 'Source was modified.' }
    if ($env:LM_SAMPLE_GAME) {
        $sampleLanguage = Join-Path $temp 'sample-translations/zh-Hans'
        $sample = Invoke-Cli @('export-vntt', $env:LM_SAMPLE_GAME, $sampleLanguage, '--json') | ConvertFrom-Json
        if ($sample.scripts -ne 261 -or $sample.textPages -ne 9279 -or $sample.namedPages -ne 6461) { throw 'Sample CLI export counts mismatch.' }
        if (@($sample.foundNameKeys.PSObject.Properties).Count -ne 80) { throw 'Sample name key count mismatch.' }
        $import = Invoke-Cli @('import-vntt', $env:LM_SAMPLE_GAME, $sampleLanguage, '--json') | ConvertFrom-Json
        if ($import.accepted -ne 9301 -or $import.changed -ne 0 -or $import.rejected -ne 0) { throw 'Sample CLI identity import failed.' }
        Write-Output 'Sample CLI: 261 scripts, 9279 pages, 6461 named pages, 80 keys; 9301 identity entries accepted.'
    }
    Write-Output 'Localization CLI checks passed: discovery, options, Unicode, duplicate basenames, identity, partial rejection, overlay, source preservation.'
}
finally {
    if (Test-Path $temp) { Remove-Item -LiteralPath $temp -Recurse -Force }
}
