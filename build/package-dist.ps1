#requires -Version 7.3
<#
.SYNOPSIS
Package a clean Git checkout as a Windows x64 release and its corresponding source.
.EXAMPLE
./build/package-dist.ps1 -OutputDirectory ../dist -ScratchDirectory ../pack-work
#>
[CmdletBinding()]
param([string] $OutputDirectory, [string] $ScratchDirectory)
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'Build the Windows distribution on Windows.' }
$root = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'dist/bundle-notices.ps1')

function Invoke-ReleaseGit([string[]] $GitArgs) {
    $result = & git -C $root @GitArgs
    if ($LASTEXITCODE) { throw "git $($GitArgs[0]) failed ($LASTEXITCODE)" }
    $result
}
function Confirm-CleanCommit([string] $Commit) {
    if ((Invoke-ReleaseGit @('status','--porcelain=v1','--untracked-files=normal')) -or
        (Invoke-ReleaseGit @('rev-parse','HEAD')) -cne $Commit) { throw 'Release requires a clean checkout of the same commit throughout the build.' }
}
function Get-Record([string] $Base, [IO.FileInfo] $File) {
    [ordered]@{ path = [IO.Path]::GetRelativePath($Base, $File.FullName).Replace('\','/'); bytes = $File.Length;
        sha256 = (Get-FileHash -LiteralPath $File.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
}
function Get-Payload([string] $Base, [string] $Name) {
    Get-ChildItem -LiteralPath (Join-Path $Base $Name) -Force -File -Recurse | Sort-Object FullName | ForEach-Object { Get-Record $Base $_ }
}
function Get-Sums($Records) { ($Records | ForEach-Object { "$($_.sha256)  $($_.path)" }) -join "`n" }

$workspace = Get-Item $root
while ($workspace -and !(Test-Path -LiteralPath (Join-Path $workspace.FullName 'AGENTS.md'))) { $workspace = $workspace.Parent }
if (!$OutputDirectory) { $OutputDirectory = if ($workspace) { Join-Path $workspace.FullName 'dist' } else { Join-Path $root 'artifacts/dist' } }
if (!$ScratchDirectory) { $ScratchDirectory = if ($workspace) { Join-Path $workspace.FullName 'tmp/p6-dist' } else { Join-Path $root 'artifacts/package-work' } }
$out = [IO.Path]::GetFullPath($OutputDirectory)
$commit = Invoke-ReleaseGit @('rev-parse','--verify','HEAD')
Confirm-CleanCommit $commit
$version = ([xml](Get-Content -LiteralPath "$root/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') { throw "Unsupported version: $version" }
$name = "LiveMakerPlayer-$version-win-x64"
$binary = "$name.zip"; $source = "LiveMakerPlayer-$version-source.zip"; $manifest = "$name.manifest.json"
$outputs = @($name, $binary, $source, $manifest)
$sumsPath = Join-Path $out 'SHA256SUMS.txt'
# All versions share one checksum index. Verify old deliveries before extending it;
# never silently bless edits or extra files in an unpacked release.
$existing = @(if (Test-Path -LiteralPath $out) {
    foreach ($index in (Get-ChildItem -LiteralPath $out -File -Filter 'LiveMakerPlayer-*-win-x64.manifest.json' | Sort-Object Name)) {
        $stem = $index.Name.Substring(0, $index.Name.Length - '.manifest.json'.Length)
        Get-Payload $out $stem
        foreach ($file in "$stem.zip", ($stem -replace '-win-x64$','-source.zip'), $index.Name) {
            Get-Record $out (Get-Item -LiteralPath "$out/$file")
        }
    }
})
if ($existing.Count -or (Test-Path -LiteralPath $sumsPath)) {
    if (!$existing.Count -or !(Test-Path -LiteralPath $sumsPath) -or
        (Compare-Object -CaseSensitive ((Get-Sums $existing) -split "`n") ([IO.File]::ReadAllLines($sumsPath)))) {
        throw 'Destination checksum index and release files differ. Specify a fresh output directory.'
    }
}
if (@($outputs | Where-Object { Test-Path -LiteralPath "$out/$_" }).Count) {
    # Never recursively overwrite an unpacked release: it may contain someone's added media or bank.
    $previous = Get-Content -LiteralPath "$out/$manifest" -Raw | ConvertFrom-Json
    if ($previous.commit -cne $commit -or $previous.version -cne $version) { throw 'Destination contains a different release. Specify a fresh output directory.' }
    Write-Host "Verified existing release: $out/$binary ($commit)"; return
}

$work = Join-Path ([IO.Path]::GetFullPath($ScratchDirectory)) ("package-" + [guid]::NewGuid().ToString('N'))
$stage = Join-Path $work 'stage'; $release = Join-Path $stage $name
[void][IO.Directory]::CreateDirectory("$release/tools")
$builtAt = [DateTimeOffset]::UtcNow.ToString('o')
Push-Location -LiteralPath $root
try {
    $sdk = & dotnet --version
    if ($LASTEXITCODE) { throw 'Cannot determine SDK version.' }
    & (Join-Path $PSScriptRoot 'publish.ps1') -OutputDirectory "$work/publish" -BundleInventoryDirectory "$work/audit" | Out-Null
} finally { Pop-Location }
foreach ($app in 'LiveMaker.Player','LiveMaker.Cli') {
    $exe, $to = if ($app -eq 'LiveMaker.Player') { 'LiveMaker.Player.exe', $release } else { 'lmplayer.exe', "$release/tools" }
    # Only these two binaries are shipped. Symbols are optional development output, not runtime dependencies.
    $extra = Get-ChildItem -LiteralPath "$work/publish/$app" -Force | Where-Object { $_.Name -notin $exe, 'LICENSE', 'LiveMaker.Core.pdb', 'LiveMaker.Media.pdb' }
    if ($extra) { throw "Review unexpected publish output before distributing: $($extra.Name -join ', ')" }
    $file = Get-Item -LiteralPath "$work/publish/$app/$exe"
    if ($file.VersionInfo.ProductVersion -cne "$version+$commit") { throw "Stale or mismatched $exe version: $($file.VersionInfo.ProductVersion)" }
    Copy-Item -LiteralPath $file.FullName -Destination $to
}
Copy-Item -LiteralPath "$root/LICENSE" -Destination $release
$readme = [IO.File]::ReadAllText("$PSScriptRoot/dist/readme.zh-CN.txt").Replace('@VERSION@',$version).Replace('@SOURCE@',$source)
[IO.File]::WriteAllText("$release/使用说明.txt", ($readme -replace '\r?\n', "`r`n"), [Text.UTF8Encoding]::new($true))
$metadata = [ordered]@{ version = $version; commit = $commit; builtUtc = $builtAt; rid = 'win-x64'; sdk = $sdk;
    publish = 'self-contained single-file ReadyToRun'; sourceArchive = $source }
$buildInfo = $metadata + @{ bundles = (Write-BundleNotices "$work/audit" $release) }
$buildInfo | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath "$release/build-info.json" -Encoding utf8NoBOM
Invoke-ReleaseGit @('archive','--format=zip',"--prefix=LiveMakerPlayer-$version-source/","--output=$stage/$source",$commit)
[IO.Compression.ZipFile]::CreateFromDirectory($release, "$stage/$binary", [IO.Compression.CompressionLevel]::Optimal, $true, [Text.Encoding]::UTF8)
$payload = @(Get-Payload $stage $name)
$archives = @($binary, $source | ForEach-Object { Get-Record $stage (Get-Item -LiteralPath "$stage/$_") })
$index = $metadata + [ordered]@{ files = $payload; archives = $archives }
$index | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath "$stage/$manifest" -Encoding utf8NoBOM
$sums = Get-Sums ($existing + $payload + $archives + @(Get-Record $stage (Get-Item -LiteralPath "$stage/$manifest")))
[IO.File]::WriteAllText("$stage/SHA256SUMS.txt", "$sums`n", [Text.UTF8Encoding]::new($false))
Confirm-CleanCommit $commit
[void][IO.Directory]::CreateDirectory($out)
foreach ($item in $outputs) { Move-Item -LiteralPath "$stage/$item" -Destination $out }
[IO.File]::Move("$stage/SHA256SUMS.txt", $sumsPath, $true)
Write-Host "Packaged: $out/$binary ($commit)"
Write-Host "Publish evidence: $work/audit"
