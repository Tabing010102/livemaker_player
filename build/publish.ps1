param(
    [string] $OutputDirectory,
    [switch] $NoReadyToRun,
    [switch] $NativeAot
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$root = Split-Path $PSScriptRoot -Parent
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
$env:HTTP_PROXY = 'http://127.0.0.1:10808'
$env:HTTPS_PROXY = $env:HTTP_PROXY
$results = foreach ($project in 'LiveMaker.Player','LiveMaker.Cli') {
    $destination = Join-Path $OutputDirectory $project
    $aot = $NativeAot -and $project -eq 'LiveMaker.Player'
    $readyToRun = !$NoReadyToRun -and !$aot
    $r2r = $readyToRun.ToString().ToLowerInvariant()
    [string[]] $extra = if ($aot) { @('-p:PublishAot=true', '-p:PublishSingleFile=false', '-p:DebugType=None', '-p:DebugSymbols=false') } else { @('-p:PublishAot=false') }
    & dotnet publish (Join-Path $root "src/$project/$project.csproj") -c Release -p:PublishProfile=win-x64 "-p:PublishReadyToRun=$r2r" @extra -o $destination | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Publish failed: $project" }
    Copy-Item (Join-Path $root 'LICENSE') $destination
    Get-ChildItem $destination -File | Where-Object { $_.Extension -in '.exe','.dll' } | ForEach-Object {
        [ordered]@{ File = $_.FullName; Bytes = $_.Length; Sha256 = (Get-FileHash $_.FullName -Algorithm SHA256).Hash; ReadyToRun = $readyToRun; NativeAot = $aot }
    }
}
$results | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $OutputDirectory 'manifest.json') -Encoding utf8
$results
