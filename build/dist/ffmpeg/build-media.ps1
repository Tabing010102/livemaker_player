#requires -Version 7.3
# Build and verify the replaceable LGPL libraries. Also usable from the FFmpeg source ZIP.
param([Parameter(Mandatory)][string] $CacheDirectory, [Parameter(Mandatory)][string] $WorkDirectory)
$ErrorActionPreference = 'Stop'
$lock = Import-PowerShellDataFile "$PSScriptRoot/lock.psd1"
$cache = [IO.Path]::GetFullPath($CacheDirectory)
$work = [IO.Path]::GetFullPath($WorkDirectory)
$payload = Join-Path $cache "ffmpeg-$($lock.Version)-win64-lgpl-shared"

function Confirm-Hash([string] $Path, [string] $Sha) {
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ine $Sha) { throw "SHA256 mismatch: $Path (expected $Sha)" }
}
function Get-InputFile([string] $Name) {
    $url, $sha = $lock.Inputs[$Name]
    $file = Join-Path $cache $Name
    if (!(Test-Path -LiteralPath $file)) {
        $part = "$file.$([guid]::NewGuid().ToString('N')).partial"
        try {
            Write-Host "Downloading $Name"
            if (([uri]$url).Host -eq 'downloads.sourceforge.net') {
                # SourceForge serves an HTML landing page to Invoke-WebRequest, but redirects curl to the archive.
                & curl.exe --fail --location --silent --show-error --output $part $url
                if ($LASTEXITCODE) { throw "Could not download $Name (curl exit $LASTEXITCODE)." }
            } else {
                Invoke-WebRequest -Uri $url -OutFile $part
            }
            Confirm-Hash $part $sha
            [IO.File]::Move($part, $file)
        } finally { [IO.File]::Delete($part) }
    } else { Confirm-Hash $file $sha }
    return $file
}
function Confirm-Payload([string] $Directory) {
    $files = [IO.Directory]::GetFiles($Directory, '*', [IO.SearchOption]::AllDirectories)
    $names = @($files | ForEach-Object { [IO.Path]::GetRelativePath($Directory,$_).Replace('\','/') })
    $diff = Compare-Object -CaseSensitive @($lock.Payload.Keys) $names
    if ($diff) { throw "Unexpected or missing FFmpeg payload files: $($diff.InputObject -join ', ')" }
    foreach ($name in $names) { Confirm-Hash "$Directory/$name" $lock.Payload[$name] }
}

[void][IO.Directory]::CreateDirectory($cache)
foreach ($name in $lock.Sources) { [void](Get-InputFile $name) } # delivered even on a warm build
if (Test-Path -LiteralPath $payload) { Confirm-Payload $payload; return $payload }
if (Test-Path -LiteralPath $work) { throw "Specify an unused FFmpeg work directory: $work" }
$kitFile = Get-InputFile $lock.Toolchain
$nasmFile = Get-InputFile $lock.Assembler
$sevenZip = (Get-Command 7z.exe -CommandType Application -ErrorAction Ignore | Select-Object -First 1).Source
if (!$sevenZip) { $sevenZip = Join-Path $env:ProgramFiles '7-Zip/7z.exe' }
if (!(Test-Path -LiteralPath $sevenZip)) { throw 'The initial FFmpeg source build requires 7-Zip (7z.exe on PATH or in Program Files/7-Zip).' }
[void][IO.Directory]::CreateDirectory($work)
$envSave = @{}
foreach ($key in 'PATH','TEMP','TMP') { $envSave[$key] = [Environment]::GetEnvironmentVariable($key) }
$candidate = Join-Path $cache ('.build-' + [guid]::NewGuid().ToString('N'))
Push-Location -LiteralPath $work
try {
    Write-Host "Building FFmpeg $($lock.Tag) from source; log: $work/build.log"
    $env:TEMP = $env:TMP = $work
    & $sevenZip x -y -bd -bso0 "-o$work" $kitFile
    if ($LASTEXITCODE) { throw 'Could not unpack verified w64devkit.' }
    [IO.Compression.ZipFile]::ExtractToDirectory($nasmFile, $work)
    $kit = "$work/w64devkit"
    $env:PATH = "$kit/bin;$work/nasm-2.16.03;$env:SystemRoot/System32"
    & "$kit/bin/tar.exe" -xJf "$cache/ffmpeg-$($lock.Version).tar.xz"
    if ($LASTEXITCODE) { throw 'Could not unpack verified FFmpeg source.' }
    & "$kit/bin/tar.exe" -xJf "$cache/gcc-16.2.0.tar.xz" gcc-16.2.0/COPYING.RUNTIME
    if ($LASTEXITCODE) { throw 'Could not extract the GCC runtime license.' }
    $src = "$work/ffmpeg-$($lock.Version)"
    Set-Location -LiteralPath $src
    & "$kit/bin/sh.exe" "$PSScriptRoot/configure-win64.sh".Replace('\','/') *> "$work/build.log"
    if ($LASTEXITCODE) { throw "FFmpeg build failed ($LASTEXITCODE): $work/build.log" }

    $bin = "$src/installed/bin"
    $media = @($lock.Payload.Keys -clike 'media/*' -replace '^media/')
    # FFmpeg installs an MSVC import library next to each DLL; these are development files.
    $expected = $media + @($media -clike '*.dll' -replace '-\d+\.dll$','.lib')
    $diff = Compare-Object -CaseSensitive $expected @(Get-ChildItem -Force -LiteralPath $bin -Name)
    if ($diff) { throw "Unreviewed FFmpeg installation: $($diff.InputObject -join ', ')" }
    $licenses = "$candidate/licenses/ffmpeg"
    [void][IO.Directory]::CreateDirectory($licenses)
    [void][IO.Directory]::CreateDirectory("$candidate/media")
    foreach ($name in $media) {
        Confirm-Hash "$bin/$name" $lock.Payload["media/$name"]
        Copy-Item -LiteralPath "$bin/$name" -Destination "$candidate/media"
    }
    Copy-Item -LiteralPath "$src/COPYING.LGPLv2.1","$src/LICENSE.md","$kit/COPYING.MinGW-w64-runtime.txt","$work/gcc-16.2.0/COPYING.RUNTIME" -Destination $licenses
    & "$PSScriptRoot/write-notices.ps1" -Source $src -Bin "$candidate/media" -Destination $licenses
    Confirm-Payload $candidate
    [IO.Directory]::Move($candidate, $payload)
} finally {
    Pop-Location
    foreach ($key in $envSave.Keys) { [Environment]::SetEnvironmentVariable($key, $envSave[$key]) }
    if (Test-Path -LiteralPath $candidate) { [IO.Directory]::Delete($candidate, $true) }
}
return $payload
