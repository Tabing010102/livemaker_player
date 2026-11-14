param(
    [Parameter(Mandatory)][string]$Kit,
    [Parameter(Mandatory)][string]$Game,
    [Parameter(Mandatory)][string]$Output,
    [ValidateSet('Native','Player')][string]$Engine = 'Player',
    [string]$Case = '', [string]$ImportSave, [string]$Scenario,
    [ValidateRange(5,7260)][int]$Seconds = 120,
    [ValidateRange(0,7260)][int]$WallTimeoutSeconds = 0,
    [ValidateRange(20,5000)][int]$IntervalMs = 100,
    [ValidateSet('project','pause','continue')][string]$Inactive = 'project',
    [string]$SoundFont, [string]$MidiBank = 'system', [string]$FontCache, [int]$LoadSlot = -1,
    [switch]$DryRun, [switch]$AutoClick, [switch]$RecordAudio, [switch]$Automated,
    [string]$LocaleEmulator = 'C:\Program Files (x86)\Locale.Emulator\LEProc.exe'
)
$ErrorActionPreference = 'Stop'
$Kit = [IO.Path]::GetFullPath($Kit); $Game = [IO.Path]::GetFullPath($Game); $Output = [IO.Path]::GetFullPath($Output)
if ((Test-Path $Output) -and (Get-ChildItem -Force $Output)) { throw "Output must be empty: $Output" }
New-Item -ItemType Directory -Force "$Output/saves","$Output/captures" | Out-Null
if ($ImportSave) { Copy-Item $ImportSave "$Output/saves/save.dat"; Copy-Item $ImportSave "$Output/imported-save.dat" }
$requestedEngine = $Engine
if ($DryRun) { $Engine = 'Player' }
if ($Automated -and ($Engine -ne 'Player' -or !$Scenario)) { throw 'Automated runs require a Player scenario.' }
$wallSeconds=if($WallTimeoutSeconds){$WallTimeoutSeconds}elseif($Automated){240}else{$Seconds+15}
$wallLimit=if($WallTimeoutSeconds){$wallTimeoutSeconds}else{$wallSeconds+5}
$settings = @{ logicalWidth=640; logicalHeight=480; gameSource='loose' }
if (Test-Path "$Game/recording-settings.json") { $settings = Get-Content "$Game/recording-settings.json" -Raw | ConvertFrom-Json -AsHashtable }
if (!("NativeCapture" -as [type])) { Add-Type -Path "$PSScriptRoot/NativeCapture.cs" }
. "$PSScriptRoot/NativeLog.ps1"
$metadata = [ordered]@{ requestedEngine=$requestedEngine; actualEngine=$Engine; dryRun=[bool]$DryRun; automated=[bool]$Automated; case=$Case; startedUtc=[DateTime]::UtcNow.ToString('O'); seconds=$Seconds; intervalMs=$IntervalMs; inactive=$Inactive; watchdog=$false }
$process = $null; $launcher = $null; $native = $null; $stdout = $null; $stderr = $null
$recorder=$null
$clock = [Diagnostics.Stopwatch]::StartNew()
try {
    if ($RecordAudio -and !$DryRun) {
        try {
            if (!("VerificationLoopback" -as [type])) { Add-Type -Path "$PSScriptRoot/LoopbackRecorder.cs" }
            $recorder=[VerificationLoopback]::Start("$Output/loopback.wav")
        } catch { @{error=$_.Exception.Message;status='unavailable'} | ConvertTo-Json | Set-Content "$Output/loopback.json" -Encoding utf8 }
    }
    if ($Engine -eq 'Player') {
        $program = "$Kit/bin/LiveMaker.Player/LiveMaker.Player.exe"
        $start = [Diagnostics.ProcessStartInfo]::new($program)
        $start.UseShellExecute=$false; $start.WorkingDirectory=$Output
        $start.RedirectStandardOutput=$true; $start.RedirectStandardError=$true
        $start.Environment['TEMP']="$Kit/work"; $start.Environment['TMP']="$Kit/work"
        $start.Environment['DOTNET_BUNDLE_EXTRACT_BASE_DIR']="$Kit/work/bundle"
        $start.Environment.Remove('LM_SOUNDFONT') | Out-Null
        if (Test-Path "$Kit/media/ffmpeg.exe") { $start.Environment['LM_FFMPEG']="$Kit/media/ffmpeg.exe"; $start.Environment['LM_FFPROBE']="$Kit/media/ffprobe.exe" }
        $arguments = @((Join-Path $Game $settings.gameSource), '--save-dir', "$Output/saves", '--timeout-ms', ($Seconds*1000).ToString(), '--wall-timeout-ms', ($wallSeconds*1000).ToString(),
            '--inactive', $Inactive, '--captures', "$Output/gpu", '--capture-at-ms', '250,500,1000,3000,5000,10000,20000,30000',
            '--report', "$Output/player-report.json", '--log', "$Output/player.log", '--perf-log', "$Output/perf.jsonl", '--coverage')
        if ($SoundFont) { $arguments += @('--soundfont',$SoundFont) }
        else { $arguments += @('--midi-bank',$MidiBank) }
        if ($FontCache) { $arguments += @('--font-cache',$FontCache) }
        if ($LoadSlot -ge 0) { $arguments += @('--load-slot',$LoadSlot.ToString()) }
        if ($DryRun -or $Automated) {
            $arguments += @('--hidden','--virtual-time','--frame-ms','32')
            if ($Automated) { $arguments+='--no-audio' }
            if (!$Scenario) {
                $steps = switch ($Case) {
                    'input' { @(@{action='click';target='A'},@{action='click';target='finish'},@{action='wait';slot=18}) }
                    'repeat-selection' { @(@{action='click';x=80;y=150},@{action='wait';ms=96},@{action='click';x=270;y=150},@{action='wait';ms=3500},@{action='click';target='repeat_finish'},@{action='wait';slot=26}) }
                    'visual-input' { @(@{action='click';target='memo'},@{action='text';text="中文测试`n第二行"},@{action='click';target='wave_button'},@{action='click';target='finish'},@{action='wait';slot=36}) }
                    'host' { @(@{action='click';target='edit'},@{action='text';text='中文输入测试'},@{action='click';target='fade'},@{action='wait';ms=2500},@{action='capture';name='host-input'}) }
                    'focus' { @(@{action='wait';ms=3500},@{action='click';target='focus_finish'},@{action='wait';slot=27}) }
                    'transient-load' { @(@{action='click';target='Load without creating mem'},@{action='wait';slot=30}) }
                    default { @() }
                }
                if ($steps.Count) {
                    $Scenario="$Output/dry-scenario.json"
                    @{name="dry-$Case";timeoutMs=($Seconds*1000);steps=@($steps)} | ConvertTo-Json -Depth 12 | Set-Content $Scenario -Encoding utf8
                }
            }
        }
        if ($Scenario) { Copy-Item $Scenario "$Output/scenario-input.json"; $arguments += @('--scenario',$Scenario) }
        elseif ($AutoClick) { $arguments += @('--auto-click','--click-ms','160') }
        foreach ($argument in $arguments) { $start.ArgumentList.Add($argument) }
        $process = [Diagnostics.Process]::Start($start)
        $stdout=$process.StandardOutput.ReadToEndAsync(); $stderr=$process.StandardError.ReadToEndAsync()
    } else {
        if (!(Test-Path $LocaleEmulator)) { throw '没有找到 Locale Emulator。' }
        $native = [IO.Path]::GetFullPath("$Kit/work/native-$([guid]::NewGuid().ToString('N'))")
        Copy-Item -Recurse "$Game/native" $native
        if ($ImportSave) { Copy-Item $ImportSave "$native/save.dat" }
        $exe = Join-Path $native 'Verify.exe'
        if (!(Test-Path $exe)) { throw '本实验缺少原版构建；请查看 kit-manifest.json 的 BlockedReason。' }
        if(!(Test-Path "$native/LiveLog.dll")){throw '本实验缺少 LiveLog.dll，请使用包含原生日志诊断的新套件。'}
        $metadata.executableSha256=(Get-FileHash $exe).Hash
        $metadata.loggerSha256=(Get-FileHash "$native/LiveLog.dll").Hash
        $metadata.launchMethod='LEProc -run (per-app ja-JP)'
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
        # This is the only native launch path. DryRun changes Engine above, before any native launch.
        $launcher=Start-Process $LocaleEmulator -ArgumentList @('-run',('"'+$exe+'"')) -WorkingDirectory $native -PassThru
        while ($clock.Elapsed.TotalSeconds -lt [Math]::Min(30,$wallLimit) -and !$process) {
            $process=Get-Process -Name Verify -ErrorAction SilentlyContinue | Where-Object { $_.Path -and [string]::Equals([IO.Path]::GetFullPath($_.Path),$exe,[StringComparison]::OrdinalIgnoreCase) } | Select-Object -First 1
            if (!$process) { Start-Sleep -Milliseconds 100 }
        }
        if (!$process) { throw '30秒内未找到原版窗口；请记录弹窗，并选择跳过或重做。' }
        # The game was started by LEProc, not by us; keep a handle open so its exit code is still readable after it exits.
        try { $null=$process.Handle } catch { $metadata.handleError=$_.Exception.Message }
    }
    $lastHash=''; $lastFile=$null; $lastDialogHash=''; $lastDialogFile=$null
    while (!$process.HasExited -and $clock.Elapsed.TotalSeconds -lt $wallLimit) {
        $process.Refresh()
        $window=if ($Engine -eq 'Native') { [NativeCapture]::GameWindow($process.Id) } else { $process.MainWindowHandle }
        if (!$DryRun -and $window -ne 0) {
            try {
                $observation=[NativeCapture]::Observe($window,$settings.logicalWidth,$settings.logicalHeight)
                $dialog=[NativeCapture]::OwnedForeground($window); $dialogFile=$null
                $suppressHostDialog=$Case -eq 'host-functions' -and ($dialog -ne [IntPtr]::Zero -or [NativeCapture]::IsDialog($window))
                $frameFile=$null; $hash=$null
                if ($observation.Foreground -and !$suppressHostDialog) {
                    $png=[NativeCapture]::CaptureWindow($window)
                    $hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($png))
                    if ($hash -ne $lastHash) { $lastFile=('{0:D8}.png' -f $clock.ElapsedMilliseconds); [IO.File]::WriteAllBytes("$Output/captures/$lastFile",$png); $lastHash=$hash }
                    $frameFile=$lastFile
                }
                if ($dialog -ne [IntPtr]::Zero -and !$suppressHostDialog) {
                    $png=[NativeCapture]::CaptureWindow($dialog); $dh=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($png))
                    if ($dh -ne $lastDialogHash) { $lastDialogFile=('dialog-{0:D8}.png' -f $clock.ElapsedMilliseconds); [IO.File]::WriteAllBytes("$Output/captures/$lastDialogFile",$png); $lastDialogHash=$dh }
                    $dialogFile=$lastDialogFile
                }
                @{elapsedMs=$clock.ElapsedMilliseconds;file=$frameFile;sha256=$hash;dialogFile=$dialogFile;observation=$observation;captureSuppressed=(!$observation.Foreground -or $suppressHostDialog)} |
                    ConvertTo-Json -Depth 6 -Compress | Add-Content "$Output/frames.jsonl" -Encoding utf8
            } catch { @{elapsedMs=$clock.ElapsedMilliseconds;error=$_.Exception.Message} | ConvertTo-Json -Compress | Add-Content "$Output/frames.jsonl" }
        }
        Start-Sleep -Milliseconds $(if ($DryRun) { 50 } else { $IntervalMs })
    }
    if (!$process.HasExited) { $metadata.watchdog=$true; $process.CloseMainWindow() | Out-Null; if (!$process.WaitForExit(3000)) { $process.Kill($true); $process.WaitForExit() } }
    $metadata.exitCode=$process.ExitCode
    if ($process.ExitCode -ne 0 -or $metadata.watchdog) { throw "程序未正常结束（exit=$($process.ExitCode), watchdog=$($metadata.watchdog)）。" }
    if ($Engine -eq 'Player' -and (Test-Path "$Output/player-report.json")) {
        $report=Get-Content "$Output/player-report.json" -Raw | ConvertFrom-Json
        if ($report.state -eq 'Faulted' -or @($report.errors).Count -gt 0) { throw 'Player报告脚本错误，请查看player-report.json。' }
    }
} finally {
    if ($process -and !$process.HasExited) { $process.Kill($true); $process.WaitForExit() }
    if ($launcher -and !$launcher.HasExited) { $launcher.Kill($true); $launcher.WaitForExit() }
    if ($recorder) { $recorder.Dispose(); $recorder.Summary | ConvertTo-Json -Depth 6 | Set-Content "$Output/loopback.json" -Encoding utf8 }
    if ($stdout) { [IO.File]::WriteAllText("$Output/console.log", $stdout.GetAwaiter().GetResult()); [IO.File]::WriteAllText("$Output/stderr.log", $stderr.GetAwaiter().GetResult()) }
    if ($native -and (Test-Path "$native/save.dat")) { Copy-Item "$native/save.dat" "$Output/saves/save.dat" }
    if ($native) { Save-NativeLogEvidence $native $Output }
    $metadata.endedUtc=[DateTime]::UtcNow.ToString('O'); $metadata.wallMs=$clock.ElapsedMilliseconds
    $metadata | ConvertTo-Json -Depth 8 | Set-Content "$Output/host.json" -Encoding utf8
    if ($process) { $process.Dispose() }; if ($launcher) { $launcher.Dispose() }
}
