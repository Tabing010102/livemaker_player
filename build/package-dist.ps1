#requires -Version 7.3
<#
.SYNOPSIS
Package a clean Git checkout as a Windows x64 release with both corresponding source archives.
.EXAMPLE
./build/package-dist.ps1 -OutputDirectory ../dist -ScratchDirectory ../pack-work
#>
[CmdletBinding()]
param([string] $OutputDirectory, [string] $ScratchDirectory, [string] $FfmpegCacheDirectory)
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
function Write-FfmpegSource([string] $Path, [string] $Cache, $Lock, [string] $Commit) {
    $prefix = [IO.Path]::GetFileNameWithoutExtension($Path) + '/'
    $zip = [IO.Compression.ZipFile]::Open($Path, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in $Lock.Sources) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, "$Cache/$file", "$prefix$file", [IO.Compression.CompressionLevel]::NoCompression)
        }
        foreach ($file in 'README.txt','lock.psd1','configure-win64.sh','build-media.ps1','write-notices.ps1','library-info.c','notice-ranges.txt','upstream-notices.txt') {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, "$PSScriptRoot/dist/ffmpeg/$file", "$prefix$file")
        }
        $writer = [IO.StreamWriter]::new($zip.CreateEntry("${prefix}BUILD-COMMIT.txt").Open())
        try { $writer.Write("LiveMakerPlayer $Commit`nFFmpeg $($Lock.Tag) $($Lock.Commit)`nw64devkit $($Lock.ToolchainCommit)`n") } finally { $writer.Dispose() }
    } finally { $zip.Dispose() }
}

$workspace = Get-Item $root
while ($workspace -and !(Test-Path -LiteralPath (Join-Path $workspace.FullName 'AGENTS.md'))) { $workspace = $workspace.Parent }
if (!$OutputDirectory) { $OutputDirectory = if ($workspace) { Join-Path $workspace.FullName 'dist' } else { Join-Path $root 'artifacts/dist' } }
if (!$ScratchDirectory) { $ScratchDirectory = if ($workspace) { Join-Path $workspace.FullName 'tmp/p6-dist' } else { Join-Path $root 'artifacts/package-work' } }
if (!$FfmpegCacheDirectory) { $FfmpegCacheDirectory = if ($workspace) { Join-Path $workspace.FullName 'tmp/ffmpeg-cache' } else { Join-Path $root 'artifacts/ffmpeg-cache' } }
$cache = [IO.Path]::GetFullPath($FfmpegCacheDirectory)
$out = [IO.Path]::GetFullPath($OutputDirectory)
$commit = Invoke-ReleaseGit @('rev-parse','--verify','HEAD')
Confirm-CleanCommit $commit
$version = ([xml](Get-Content -LiteralPath "$root/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') { throw "Unsupported version: $version" }
$name = "LiveMakerPlayer-$version-win-x64"
$binary = "$name.zip"; $source = "LiveMakerPlayer-$version-source.zip"; $manifest = "$name.manifest.json"
$ffmpegSource = "LiveMakerPlayer-$version-ffmpeg-source.zip"
$outputs = @($name, $binary, $source, $ffmpegSource, $manifest)
$sumsPath = Join-Path $out 'SHA256SUMS.txt'
# All versions share one checksum index. Verify old deliveries before extending it;
# never silently bless edits or extra files in an unpacked release.
$existing = @(if (Test-Path -LiteralPath $out) {
    foreach ($index in (Get-ChildItem -LiteralPath $out -File -Filter 'LiveMakerPlayer-*-win-x64.manifest.json' | Sort-Object Name)) {
        $stem = $index.Name.Substring(0, $index.Name.Length - '.manifest.json'.Length)
        $previous = Get-Content -LiteralPath $index.FullName -Raw | ConvertFrom-Json
        $oldFiles = @(Get-Payload $out $stem)
        if (Compare-Object -CaseSensitive @($previous.files.path) @($oldFiles.path)) { throw "Unexpected or missing unpacked files for $stem" }
        $oldFiles
        $archiveNames = @("$stem.zip", ($stem -replace '-win-x64$','-source.zip'))
        $sidecar = $stem -replace '-win-x64$','-ffmpeg-source.zip'
        if ($previous.ffmpegSourceArchive -ceq $sidecar) { $archiveNames += $sidecar }
        elseif ($previous.ffmpegSourceArchive -or (Test-Path -LiteralPath "$out/$sidecar")) { throw "Unreviewed FFmpeg source archive for $stem" }
        if (Compare-Object -CaseSensitive $archiveNames @($previous.archives.path)) { throw "Unexpected archive inventory for $stem" }
        foreach ($file in ($archiveNames + $index.Name)) {
            Get-Record $out (Get-Item -LiteralPath "$out/$file")
        }
    }
})
if (Test-Path -LiteralPath $out) {
    $orphan = Get-ChildItem -LiteralPath $out -File -Filter 'LiveMakerPlayer-*.zip' | Where-Object { $_.Name -cnotin $existing.path }
    if ($orphan) { throw "Archive with no release manifest: $($orphan.Name -join ', ')" }
}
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
$ffmpeg = Import-PowerShellDataFile "$PSScriptRoot/dist/ffmpeg/lock.psd1"
$mediaPayload = & "$PSScriptRoot/dist/ffmpeg/build-media.ps1" -CacheDirectory $cache -WorkDirectory "$work/ffmpeg-work"
$builtAt = [DateTimeOffset]::UtcNow.ToString('o')
Push-Location -LiteralPath $root
try {
    $sdk = & dotnet --version
    if ($LASTEXITCODE) { throw 'Cannot determine SDK version.' }
    & (Join-Path $PSScriptRoot 'publish.ps1') -OutputDirectory "$work/publish" -BundleInventoryDirectory "$work/audit" | Out-Null
} finally { Pop-Location }
foreach ($app in 'LiveMaker.Player','LiveMaker.Cli') {
    $exe, $to = if ($app -eq 'LiveMaker.Player') { 'LiveMaker.Player.exe', $release } else { 'lmplayer.exe', "$release/tools" }
    $ship = @($exe)
    if ($app -eq 'LiveMaker.Player') { $ship += 'raylib.dll' }
    $allowed = $ship + @('LICENSE', 'LiveMaker.Core.pdb', 'LiveMaker.Media.pdb')
    $extra = Get-ChildItem -LiteralPath "$work/publish/$app" -Force | Where-Object { $_.Name -notin $allowed }
    if ($extra) { throw "Review unexpected publish output before distributing: $($extra.Name -join ', ')" }
    $file = Get-Item -LiteralPath "$work/publish/$app/$exe"
    if ($file.VersionInfo.ProductVersion -cne "$version+$commit") { throw "Stale or mismatched $exe version: $($file.VersionInfo.ProductVersion)" }
    foreach ($nameToShip in $ship) { Copy-Item -LiteralPath "$work/publish/$app/$nameToShip" -Destination $to }
}
Copy-Item -LiteralPath "$root/LICENSE" -Destination $release
$readme = [IO.File]::ReadAllText("$PSScriptRoot/dist/readme.zh-CN.txt").Replace('@VERSION@',$version).Replace('@SOURCE@',$source).Replace('@FFMPEG_SOURCE@',$ffmpegSource)
[IO.File]::WriteAllText("$release/使用说明.txt", ($readme -replace '\r?\n', "`r`n"), [Text.UTF8Encoding]::new($true))
$metadata = [ordered]@{ version = $version; commit = $commit; builtUtc = $builtAt; rid = 'win-x64'; sdk = $sdk;
    publish = 'self-contained single-file ReadyToRun'; sourceArchive = $source; ffmpegSourceArchive = $ffmpegSource
    ffmpeg = [ordered]@{ version = $ffmpeg.Version; tag = $ffmpeg.Tag; upstreamCommit = $ffmpeg.Commit; license = 'LGPL-2.1-or-later'; build = 'win64 shared, native software decode'; configuration = 'licenses/ffmpeg/build.txt' } }
$buildInfo = $metadata + @{ bundles = (Write-BundleNotices "$work/audit" $release $ffmpeg $ffmpegSource) }
Copy-Item -LiteralPath "$mediaPayload/media" -Recurse -Destination $release
Copy-Item -LiteralPath "$mediaPayload/licenses/ffmpeg" -Recurse -Destination "$release/licenses"
$buildInfo | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath "$release/build-info.json" -Encoding utf8NoBOM
$expected = @('LiveMaker.Player.exe','raylib.dll','tools/lmplayer.exe','LICENSE','使用说明.txt','build-info.json','THIRD-PARTY-NOTICES.txt',
    'licenses/dotnet-LICENSE.txt','licenses/dotnet-THIRD-PARTY-NOTICES.txt') + @($ffmpeg.Payload.Keys)
$payload = @(Get-Payload $stage $name)
$diff = Compare-Object -CaseSensitive @($expected | ForEach-Object { "$name/$_" }) @($payload.path)
if ($diff) { throw "Unexpected or missing release files: $($diff.InputObject -join ', ')" }
Invoke-ReleaseGit @('archive','--format=zip',"--prefix=LiveMakerPlayer-$version-source/","--output=$stage/$source",$commit)
Write-FfmpegSource "$stage/$ffmpegSource" $cache $ffmpeg $commit
[IO.Compression.ZipFile]::CreateFromDirectory($release, "$stage/$binary", [IO.Compression.CompressionLevel]::Optimal, $true, [Text.Encoding]::UTF8)
$archives = @($binary, $source, $ffmpegSource | ForEach-Object { Get-Record $stage (Get-Item -LiteralPath "$stage/$_") })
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
