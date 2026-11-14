param(
    [Parameter(Mandatory)][string]$Kit,
    [Parameter(Mandatory)][string]$Output,
    [string]$LocaleEmulator = 'C:\Program Files (x86)\Locale.Emulator\LEProc.exe',
    [string]$ImportSave,
    [switch]$IncludeFrame,
    [ValidateRange(10, 1800)][int]$Seconds = 180,
    [ValidateRange(50, 5000)][int]$IntervalMs = 100
)
$ErrorActionPreference = 'Stop'
$Kit = [IO.Path]::GetFullPath($Kit)
$Output = [IO.Path]::GetFullPath($Output)
if ((Test-Path $Output) -and (Get-ChildItem -Force $Output)) { throw "Output must be empty: $Output" }
if (!(Test-Path $LocaleEmulator)) { throw "Locale Emulator not found: $LocaleEmulator" }
New-Item -ItemType Directory -Force $Output | Out-Null
$runRoot = Join-Path $Kit 'runs'
New-Item -ItemType Directory -Force $runRoot | Out-Null
$native = Join-Path $runRoot ('native-' + [Guid]::NewGuid().ToString('N'))
Copy-Item -Recurse (Join-Path $Kit 'native') $native
New-Item -ItemType Directory (Join-Path $Output 'native') | Out-Null
Copy-Item (Join-Path $Kit 'kit-manifest.json') $Output
$template = Join-Path $PSScriptRoot 'results-template.json'
if (!(Test-Path $template)) { $template = Join-Path $PSScriptRoot '../docs/verification/results-template.json' }
$results = Get-Content $template -Raw | ConvertFrom-Json -AsHashtable
$results.kitId = (Get-Content (Join-Path $Kit 'kit-manifest.json') -Raw | ConvertFrom-Json).KitId
$results | ConvertTo-Json -Depth 10 | Set-Content -Encoding utf8 (Join-Path $Output 'results.json')
$settings = @{ logicalWidth = 640; logicalHeight = 480 }
if (Test-Path (Join-Path $Kit 'recording-settings.json')) {
    $settings = Get-Content (Join-Path $Kit 'recording-settings.json') -Raw | ConvertFrom-Json -AsHashtable
    Copy-Item (Join-Path $Kit 'recording-settings.json') $Output
}
if (Test-Path (Join-Path $Kit 'focus-variant.json')) { Copy-Item (Join-Path $Kit 'focus-variant.json') $Output }
if ($ImportSave) {
    Copy-Item $ImportSave (Join-Path $native 'save.dat')
    Copy-Item $ImportSave (Join-Path $Output 'imported-save.dat')
}
$captures = Join-Path $Output 'captures'
New-Item -ItemType Directory $captures | Out-Null
Add-Type -Path (Join-Path $PSScriptRoot 'NativeCapture.cs')
$exe = Join-Path $native 'Verify.exe'
$metadata = @{ startedUtc = [DateTime]::UtcNow.ToString('O'); os = [Environment]::OSVersion.VersionString; powershell = $PSVersionTable.PSVersion.ToString();
    executableSha256 = (Get-FileHash $exe -Algorithm SHA256).Hash; runDirectory = $native; intervalMs = $IntervalMs; seconds = $Seconds; importSave = [bool]$ImportSave }
$metadata | ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $Output 'host.json')
if ($settings.instructions) { Write-Output $settings.instructions }
elseif (Test-Path (Join-Path $Kit 'focus-variant.json')) { Write-Output 'Focus probe starts directly. After 3s, Alt+Tab away for 5s, return, then click Finish.' }
else { Write-Output 'Select Run automatic suite (or Load player slot 14 for interop). Keep the game unobscured and not minimized.' }
# Only this user-operated script launches the original runtime.
# LEProc -run only uses the per-application profile beside the exe; without it LE opens LEGUI instead of the game.
Set-Content -LiteralPath "$exe.le.config" -Encoding utf8 -Value @'
<?xml version="1.0" encoding="utf-8"?>
<LEConfig>
  <Profiles>
    <Profile Name="LiveMaker verification (ja-JP)" Guid="5b0f3c2e-7d4a-4e61-9a8f-2c6d1e0b7a93" MainMenu="false">
      <Parameter></Parameter>
      <Location>ja-JP</Location>
      <Timezone>Tokyo Standard Time</Timezone>
      <RunAsAdmin>false</RunAsAdmin>
      <RedirectRegistry>true</RedirectRegistry>
      <IsAdvancedRedirection>false</IsAdvancedRedirection>
      <RunWithSuspend>false</RunWithSuspend>
    </Profile>
  </Profiles>
</LEConfig>
'@
Start-Process -FilePath $LocaleEmulator -ArgumentList @('-run', ('"' + $exe + '"')) -WorkingDirectory $native | Out-Null
$clock = [Diagnostics.Stopwatch]::StartNew()
$game = $null
while ($clock.Elapsed.TotalSeconds -lt 30 -and !$game) {
    $game = Get-Process -Name Verify -ErrorAction SilentlyContinue | Where-Object { $_.Path -and [string]::Equals([IO.Path]::GetFullPath($_.Path), $exe, [StringComparison]::OrdinalIgnoreCase) } | Select-Object -First 1
    if (!$game) { Start-Sleep -Milliseconds 100 }
}
if (!$game) { throw 'Native process not found after 30s. Record the LE/error dialog and return this directory.' }
try { $null = $game.Handle } catch { }
$lastHash = ''
$lastDialogHash = ''
$lastFrameFile = $null
$lastDialogFile = $null
while (!$game.HasExited -and $clock.Elapsed.TotalSeconds -lt $Seconds) {
    $game.Refresh()
    $window = [NativeCapture]::GameWindow($game.Id)
    if ($window -ne 0) {
        $time = $clock.ElapsedMilliseconds
        try {
            $observation = [NativeCapture]::Observe($window, $settings.logicalWidth, $settings.logicalHeight)
            $png = if ($IncludeFrame) { [NativeCapture]::CaptureWindow($window) } else { [NativeCapture]::Capture($window) }
            $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($png))
            if ($hash -ne $lastHash) {
                $lastFrameFile = '{0:D8}.png' -f $time
                [IO.File]::WriteAllBytes((Join-Path $captures $lastFrameFile), $png)
                $lastHash = $hash
            }
            $dialogFile = $null
            $dialogTitle = $null
            $dialogHash = $null
            $dialog = [NativeCapture]::OwnedForeground($window)
            if ($dialog -ne [IntPtr]::Zero) {
                $dialogPng = [NativeCapture]::CaptureWindow($dialog)
                $dialogHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($dialogPng))
                $dialogTitle = [NativeCapture]::Title($dialog)
                if ($dialogHash -ne $lastDialogHash) {
                    $lastDialogFile = 'dialog-{0:D8}.png' -f $time
                    [IO.File]::WriteAllBytes((Join-Path $captures $lastDialogFile), $dialogPng)
                    $lastDialogHash = $dialogHash
                }
                $dialogFile = $lastDialogFile
            }
            @{ elapsedMs = $time; sha256 = $hash; file = $lastFrameFile; title = [NativeCapture]::Title($window); observation = $observation;
                dialogFile = $dialogFile; dialogTitle = $dialogTitle; dialogSha256 = $dialogHash } | ConvertTo-Json -Depth 5 -Compress | Add-Content -Encoding utf8 (Join-Path $Output 'frames.jsonl')
        } catch {
            @{ elapsedMs = $time; error = $_.Exception.Message } | ConvertTo-Json -Compress | Add-Content -Encoding utf8 (Join-Path $Output 'frames.jsonl')
        }
    }
    Start-Sleep -Milliseconds $IntervalMs
}
if (!$game.HasExited) {
    Write-Output 'Capture deadline reached; closing the test copy.'
    $game.CloseMainWindow() | Out-Null
    if (!$game.WaitForExit(5000)) { $game.Kill($true); $game.WaitForExit() }
}
if (Test-Path (Join-Path $native 'save.dat')) { Copy-Item (Join-Path $native 'save.dat') (Join-Path $Output 'native/save.dat') }
$metadata.endedUtc = [DateTime]::UtcNow.ToString('O')
$metadata.processExited = $game.HasExited
$metadata | ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $Output 'host.json')
Write-Output "Capture complete. Fill results.json and collect the feedback files from: $Output"
Write-Output 'Expected native save: native/save.dat. If absent, check %LOCALAPPDATA%/LiveMaker Verification Kit v1/save.dat and copy it into native/.'
