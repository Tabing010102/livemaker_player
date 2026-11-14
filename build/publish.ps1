param(
    [string] $OutputDirectory,
    [switch] $NoReadyToRun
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
    $r2r = (!$NoReadyToRun).ToString().ToLowerInvariant()
    & dotnet publish (Join-Path $root "src/$project/$project.csproj") -c Release -p:PublishProfile=win-x64 "-p:PublishReadyToRun=$r2r" -o $destination | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Publish failed: $project" }
    Copy-Item (Join-Path $root 'LICENSE') $destination
    Get-ChildItem $destination -Filter '*.exe' | ForEach-Object {
        [ordered]@{ File = $_.FullName; Bytes = $_.Length; Sha256 = (Get-FileHash $_.FullName -Algorithm SHA256).Hash; ReadyToRun = !$NoReadyToRun }
    }
}
$results | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $OutputDirectory 'manifest.json') -Encoding utf8
$results
