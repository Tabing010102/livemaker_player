param(
    [Parameter(Mandatory)][string]$Output,
    [string]$SampleGame = $env:LM_SAMPLE_GAME
)
$ErrorActionPreference = 'Stop'
if (!$SampleGame) { throw 'Specify -SampleGame or LM_SAMPLE_GAME.' }
$Output = [IO.Path]::GetFullPath($Output)
if ((Test-Path $Output) -and (Get-ChildItem -Force $Output)) { throw "Output must be empty: $Output" }
New-Item -ItemType Directory -Force (Join-Path $Output 'native') | Out-Null
# Copies only. The original executable is launched solely by the user-operated recorder.
Copy-Item (Join-Path $SampleGame 'Game.exe') (Join-Path $Output 'native/Verify.exe')
Copy-Item (Join-Path $SampleGame 'live.dll') (Join-Path $Output 'native/live.dll')
$assets = foreach ($name in 'Verify.exe', 'live.dll') {
    $file = Get-Item (Join-Path $Output "native/$name")
    @{ path = "native/$name"; bytes = $file.Length; sha256 = (Get-FileHash $file.FullName).Hash.ToLowerInvariant(); origin = "LM_SAMPLE_GAME/$name (Game.exe copied as Verify.exe)" }
}
@{ version = 1; kitId = 'lm3-fix-vis02-sample-context'; experiments = @(); assets = @($assets); expectedScreenshots = @(); focusVariants = @(); entryPoints = @() } |
    ConvertTo-Json -Depth 5 | Set-Content -Encoding utf8 (Join-Path $Output 'kit-manifest.json')
@{ logicalWidth = 800; logicalHeight = 600; gameSource = 'native/Verify.exe';
    instructions = 'FIX-VIS-02: choose new game, advance to the first map, then inspect LOAD confirmation / save comment / password. See the verification README.' } |
    ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $Output 'recording-settings.json')
Write-Output "Prepared read-only-source context copy: $Output (no executable was run)."
