param(
    [string] $OutputDirectory,
    [switch] $NoReadyToRun,
    [switch] $NativeAot,
    [string] $SoundFont,
    [string] $SoundFontLicense,
    # Optional build evidence for package-dist; never copied into the executable directory.
    [string] $BundleInventoryDirectory
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$root = Split-Path $PSScriptRoot -Parent
if ($SoundFont -or $SoundFontLicense) {
    if (!$SoundFont -or !$SoundFontLicense) { throw 'Specify both -SoundFont FILE.sf2 and -SoundFontLicense FILE.' }
    $SoundFont = (Resolve-Path -LiteralPath $SoundFont).Path
    $SoundFontLicense = (Resolve-Path -LiteralPath $SoundFontLicense).Path
    if ([IO.Path]::GetExtension($SoundFont) -ine '.sf2') { throw 'Only user-provided SF2 files can be bundled.' }
    $header = [IO.File]::OpenRead($SoundFont)
    try {
        $bytes = [byte[]]::new(12)
        if ($header.Read($bytes, 0, 12) -ne 12 -or [Text.Encoding]::ASCII.GetString($bytes, 0, 4) -ne 'RIFF' -or [Text.Encoding]::ASCII.GetString($bytes, 8, 4) -ne 'sfbk') {
            throw 'SoundFont must be a RIFF sfbk file.'
        }
    } finally { $header.Dispose() }
}
if (!$OutputDirectory) {
    $workspace = $root
    while (!(Test-Path (Join-Path $workspace 'AGENTS.md'))) {
        $parent = Split-Path $workspace -Parent
        if (!$parent -or $parent -eq $workspace) { throw 'Specify -OutputDirectory outside the source tree.' }
        $workspace = $parent
    }
    $OutputDirectory = Join-Path $workspace 'tmp/p5-rel/publish'
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$results = foreach ($project in 'LiveMaker.Player','LiveMaker.Cli') {
    $destination = Join-Path $OutputDirectory $project
    $aot = $NativeAot -and $project -eq 'LiveMaker.Player'
    $readyToRun = !$NoReadyToRun -and !$aot
    $r2r = $readyToRun.ToString().ToLowerInvariant()
    [string[]] $extra = if ($aot) { @('-p:PublishAot=true', '-p:PublishSingleFile=false', '-p:DebugType=None', '-p:DebugSymbols=false') } else { @('-p:PublishAot=false') }
    if ($BundleInventoryDirectory) {
        $extra += "-p:CustomAfterMicrosoftCommonTargets=$PSScriptRoot/dist/bundle-inventory.targets", "-p:DistInventoryDirectory=$([IO.Path]::GetFullPath($BundleInventoryDirectory))"
    }
    & dotnet publish (Join-Path $root "src/$project/$project.csproj") -c Release -p:PublishProfile=win-x64 "-p:PublishReadyToRun=$r2r" @extra -o $destination | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Publish failed: $project" }
    Copy-Item (Join-Path $root 'LICENSE') $destination
    if ($SoundFont -and $project -eq 'LiveMaker.Player') {
        $banks = Join-Path $destination 'soundfonts'
        New-Item -ItemType Directory -Force $banks | Out-Null
        Copy-Item -LiteralPath $SoundFont -Destination $banks
        $licenseName = [IO.Path]::GetFileNameWithoutExtension($SoundFont) + '.LICENSE.txt'
        Copy-Item -LiteralPath $SoundFontLicense -Destination (Join-Path $banks $licenseName)
        foreach ($file in @((Join-Path $banks ([IO.Path]::GetFileName($SoundFont))), (Join-Path $banks $licenseName))) {
            [ordered]@{ File = $file; Bytes = (Get-Item -LiteralPath $file).Length; Sha256 = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash; Kind = 'user-soundfont' }
        }
    }
    Get-ChildItem $destination -File | Where-Object { $_.Extension -in '.exe','.dll' } | ForEach-Object {
        [ordered]@{ File = $_.FullName; Bytes = $_.Length; Sha256 = (Get-FileHash $_.FullName -Algorithm SHA256).Hash; ReadyToRun = $readyToRun; NativeAot = $aot }
    }
}
$results | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $OutputDirectory 'manifest.json') -Encoding utf8
$results
