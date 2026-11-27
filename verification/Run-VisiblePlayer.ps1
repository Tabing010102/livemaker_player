param(
    [Parameter(Mandatory)][string]$Player,
    [Parameter(Mandatory)][string]$Kit,
    [Parameter(Mandatory)][string]$Output,
    [ValidateSet('project', 'pause', 'continue')][string]$Inactive = 'project',
    [ValidateRange(10, 300)][int]$Seconds = 45,
    [string]$SoundFont = $env:LM_SOUNDFONT
)
$ErrorActionPreference = 'Stop'
$Output = [IO.Path]::GetFullPath($Output)
if ((Test-Path $Output) -and (Get-ChildItem -Force $Output)) { throw "Output must be empty: $Output" }
New-Item -ItemType Directory -Force (Join-Path $Output 'captures') | Out-Null
Add-Type -Path (Join-Path $PSScriptRoot 'NativeCapture.cs')
Copy-Item (Join-Path $Kit 'kit-manifest.json') $Output
$template = Join-Path $PSScriptRoot 'results-template.json'
if (!(Test-Path $template)) { $template = Join-Path $PSScriptRoot '../docs/verification/results-template.json' }
$results = Get-Content $template -Raw | ConvertFrom-Json -AsHashtable
$results.kitId = (Get-Content (Join-Path $Kit 'kit-manifest.json') -Raw | ConvertFrom-Json).KitId
$results | ConvertTo-Json -Depth 10 | Set-Content -Encoding utf8 (Join-Path $Output 'results.json')
$settings = @{ logicalWidth = 640; logicalHeight = 480; gameSource = 'loose' }
if (Test-Path (Join-Path $Kit 'recording-settings.json')) {
    $settings = Get-Content (Join-Path $Kit 'recording-settings.json') -Raw | ConvertFrom-Json -AsHashtable
    Copy-Item (Join-Path $Kit 'recording-settings.json') $Output
}
$arguments = @((Join-Path $Kit $settings.gameSource), '--inactive', $Inactive, '--timeout-ms', ($Seconds * 1000), '--wall-timeout-ms', (($Seconds + 15) * 1000),
    '--save-dir', (Join-Path $Output 'saves'), '--captures', (Join-Path $Output 'gpu'), '--capture-at-ms', '5000,10000,15000,20000,25000,30000',
    '--report', (Join-Path $Output 'player-report.json'), '--log', (Join-Path $Output 'player.log'))
if ($SoundFont) { $arguments += @('--soundfont', $SoundFont) }
$quoted = $arguments | ForEach-Object { '"' + $_.ToString().Replace('"', '\"') + '"' }
$previousData = $env:LM_DATA_DIR
try {
    $env:LM_DATA_DIR = $Output
    $game = Start-Process -FilePath ([IO.Path]::GetFullPath($Player)) -ArgumentList $quoted -PassThru
} finally { $env:LM_DATA_DIR = $previousData }
$clock = [Diagnostics.Stopwatch]::StartNew()
$lastHash = ''
$lastFrameFile = $null
while (!$game.HasExited -and $clock.Elapsed.TotalSeconds -lt $Seconds + 15) {
    $game.Refresh()
    if ($game.MainWindowHandle -ne 0) {
        try {
            $time = $clock.ElapsedMilliseconds
            $observation = [NativeCapture]::Observe($game.MainWindowHandle, $settings.logicalWidth, $settings.logicalHeight)
            $png = [NativeCapture]::CaptureWindow($game.MainWindowHandle)
            $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($png))
            if ($hash -ne $lastHash) {
                $lastFrameFile = '{0:D8}.png' -f $time
                [IO.File]::WriteAllBytes((Join-Path $Output "captures/$lastFrameFile"), $png)
                $lastHash = $hash
            }
            @{ elapsedMs = $time; file = $lastFrameFile; sha256 = $hash; observation = $observation } | ConvertTo-Json -Depth 5 -Compress | Add-Content -Encoding utf8 (Join-Path $Output 'frames.jsonl')
        } catch { @{ elapsedMs = $clock.ElapsedMilliseconds; error = $_.Exception.Message } | ConvertTo-Json -Compress | Add-Content -Encoding utf8 (Join-Path $Output 'frames.jsonl') }
    }
    Start-Sleep -Milliseconds 100
}
if (!$game.HasExited) { $game.Kill($true); $game.WaitForExit() }
@{ inactive = $Inactive; seconds = $Seconds; game = [IO.Path]::GetFullPath($Kit); processExited = $game.HasExited } | ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $Output 'host.json')
Write-Output "Fill results.json and return this directory: $Output"
