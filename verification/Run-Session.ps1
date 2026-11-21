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
    [switch]$Unattended, [switch]$Hidden, [hashtable]$Automation=@{},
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
if (!("NativeSmokeJob" -as [type])) { Add-Type -Path "$PSScriptRoot/NativeCapture.cs","$PSScriptRoot/NativeSmokeHost.cs" }
. "$PSScriptRoot/NativeLog.ps1"
$metadata = [ordered]@{ requestedEngine=$requestedEngine; actualEngine=$Engine; dryRun=[bool]$DryRun; automated=[bool]$Automated; case=$Case; startedUtc=[DateTime]::UtcNow.ToString('O'); seconds=$Seconds; intervalMs=$IntervalMs; inactive=$Inactive; watchdog=$false }
$process = $null; $launcher = $null; $native = $null; $stdout = $null; $stderr = $null
$recorder=$null;$job=$null;$driver=$null;$nativeHandle=0;$progress=$null;$closed=$false;$pending=$null;$actionsDone=@{};$dialogSeen=@{}
$metadata.unattended=[bool]$Unattended;$metadata.actions=@();$metadata.dialogs=@();$metadata.failure=$false
$metadata.launchAttempts=0;$metadata.launchFailures=@()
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
        if($Hidden -and !$DryRun -and !$Automated){$arguments+='--hidden'}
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
                    'transient-load' { @(@{action='click';target='Cold load'},@{action='wait';slot=30}) }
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
        $progress=New-NativeProgress $native
        $launchDeadline=$clock.ElapsedMilliseconds+[Math]::Min(30000,[int]($wallLimit*1000))
        while(!$process){
            $metadata.launchAttempts++
            $job=[NativeSmokeJob]::new();$oldHost=$env:LM_PROBE_HOST_PID
            try{$env:LM_PROBE_HOST_PID="$PID";$launcher=$job.Launch($LocaleEmulator,('-run'+' "'+$exe+'"'),$native)}finally{$env:LM_PROBE_HOST_PID=$oldHost}
            $earlyFailure=$false
            while ($clock.ElapsedMilliseconds -lt $launchDeadline -and !$process) {
                $process=Get-Process -Name Verify -ErrorAction SilentlyContinue | Where-Object { $_.Path -and [string]::Equals([IO.Path]::GetFullPath($_.Path),$exe,[StringComparison]::OrdinalIgnoreCase) } | Select-Object -First 1
                if(Test-Path "$native/probe-process.json"){$published=Get-Content "$native/probe-process.json" -Raw|ConvertFrom-Json;if($published.receiverPid -eq $PID){$nativeHandle=[long]$published.handle}}
                if($nativeHandle -and [NativeSmokeHost]::Exited($nativeHandle)){$metadata.exitCode=[NativeSmokeHost]::ExitCode($nativeHandle);throw "Native exited before window discovery (exit=$($metadata.exitCode))"}
                if(!$process -and !$nativeHandle -and !(Test-Path "$native/dbglog.txt") -and $launcher.HasExited -and $launcher.ExitCode -ne 0){
                    $record=@{attempt=$metadata.launchAttempts;exitCode=$launcher.ExitCode;elapsedMs=$clock.ElapsedMilliseconds}
                    $metadata.launchFailures+=@($record);$earlyFailure=$true
                    $launcher.WaitForExit();$launcher.Dispose();$launcher=$null;$job.Dispose();$job=$null
                    if($metadata.launchFailures.Count -ge 3){throw "Locale Emulator failed before native startup after 3 attempts."}
                    break
                }
                if (!$process) { Start-Sleep -Milliseconds 100 }
            }
            if($process){break}
            if($earlyFailure){continue}
            throw '30秒内未找到原版窗口；请记录弹窗，并选择跳过或重做。'
        }
        if (!$process) { throw '30秒内未找到原版窗口；请记录弹窗，并选择跳过或重做。' }
        # The game was started by LEProc, not by us; keep a handle open so its exit code is still readable after it exits.
        try { $null=$process.Handle } catch { $metadata.handleError=$_.Exception.Message }
    }
    $lastHash=''; $lastFile=$null; $lastDialogHash=''; $lastDialogFile=$null
    $lastProgressMs=$clock.ElapsedMilliseconds;$windowReadyMs=$null
    if($Unattended -and !$DryRun -and $Automation.actions.Count){$driver=[NativeSmokeInput]::new($false)}
    while (!$process.HasExited -and $clock.Elapsed.TotalSeconds -lt $wallLimit) {
        $process.Refresh()
        $window=if ($Engine -eq 'Native') { [NativeCapture]::GameWindow($process.Id) } else { $process.MainWindowHandle }
        $now=$clock.ElapsedMilliseconds
        if($progress){Read-NativeProgress $progress $now;if($progress.changed){$lastProgressMs=$now}}
        if($window -ne 0 -and $null -eq $windowReadyMs){$windowReadyMs=$now}
        if(!$DryRun -and ($Unattended -or ($Engine -eq 'Native' -and $Case -ne 'host-functions'))){
            foreach($dialog in [NativeSmokeHost]::Dialogs($process.Id)){
                $key="$($dialog.Handle)|$($dialog.Text)"
                if($dialogSeen.ContainsKey($key)){continue};$dialogSeen[$key]=$true
                $png="$Output/captures/dialog-$now.png";try{[IO.File]::WriteAllBytes($png,[NativeCapture]::CaptureWindow([IntPtr]$dialog.Handle))}catch{$png=$null}
                $body=Get-NativeDialogBody $dialog $png $native
                $expected=$closed -and $Automation.closePrompt -and $body.text.Contains($Automation.closePrompt)
                $metadata.dialogs+=@{class=$dialog.Class;title=$dialog.Title;text=$body.text;textSource=$body.source;staticTexts=$dialog.StaticTexts;buttons=@($dialog.Buttons|ForEach-Object {@{id=$_.Id;text=$_.Text}});capture=$png;expectedClose=[bool]$expected}
                if(!$Unattended){continue}
                if(!$expected){throw "Unexpected dialog: $($dialog.Title): $($body.text)"}
                $button=@($dialog.Buttons|Where-Object {$_.Id -in 1,6}|Select-Object -First 1)
                if(!$button.Count){throw 'Close dialog has no Yes/OK button'}
                [NativeSmokeHost]::Press($button[0].Handle)
            }
        }
        if($Unattended -and !$DryRun){
            if($driver){
                $driver.Pump()
                if($pending -and $now -ge $pending.at){
                    switch($pending.phase){
                        'hover' {$driver.Down($window);$pending.record.downMs=$clock.ElapsedMilliseconds;$pending.phase='down';$pending.at=$clock.ElapsedMilliseconds+100}
                        'down' {$driver.Up();$pending.record.upMs=$clock.ElapsedMilliseconds;$pending=$null}
                        'away' {$driver.Back($window);$pending.record.backMs=$clock.ElapsedMilliseconds;$pending=$null}
                    }
                }
                for($i=0;$i -lt $Automation.actions.Count;$i++){
                    $action=$Automation.actions[$i]
                    $ready=$null -ne $windowReadyMs -and $now-$windowReadyMs -ge $action.delayMs
                    if($Engine -eq 'Native' -and $action.page){$ready=$ready -and $progress.pages.ContainsKey($action.page)}
                    if(!$actionsDone.ContainsKey($i) -and $ready -and $window -ne 0 -and !$pending){
                        $record=@{kind=$action.kind;startMs=$now}
                        if($action.kind -eq 'focus-away'){$driver.Focus($window);$driver.Away();$record.awayMs=$clock.ElapsedMilliseconds;$pending=@{phase='away';at=$clock.ElapsedMilliseconds+$action.durationMs;record=$record}}
                        else{$point=$driver.Move($window,$action.x,$action.y,$settings.logicalWidth,$settings.logicalHeight,($Engine -eq 'Native'));$record.target=$point;$record.moveMs=$clock.ElapsedMilliseconds;$record.x=$point.X;$record.y=$point.Y;$pending=@{phase='hover';at=$clock.ElapsedMilliseconds+120;record=$record}}
                        $metadata.actions+=@($record);$actionsDone[$i]=$true
                    }
                }
            }
            if(!$closed -and $Automation.closeAfterMs -and $null -ne $windowReadyMs -and $now-$windowReadyMs -ge $Automation.closeAfterMs){
                $png="$Output/captures/review-ready.png";[IO.File]::WriteAllBytes($png,[NativeCapture]::CaptureWindow($window))
                $metadata.nonWhiteSamples=[NativeSmokeHost]::NonWhiteSamples($window)
                [NativeSmokeHost]::Close($window);$closed=$true
            }
            $stall=if($Automation.stallSeconds){[int]$Automation.stallSeconds}else{12}
            if($progress -and !$closed -and $now-$lastProgressMs -ge $stall*1000){$metadata.stopKind='stall';$metadata.tail=$progress.tail;throw "No new LiveLog lines for ${stall}s"}
        }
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
        if ($report.state -eq 'Faulted' -or @($report.errors).Count -gt 0) { throw ('Player报告脚本错误：'+($report.errors -join '; ')) }
    }
    if($Unattended -and $Engine -eq 'Native'){
        Read-NativeProgress $progress $clock.ElapsedMilliseconds
        if(!$closed -and $progress.tail.type -ne 'Terminate'){throw 'Native exited before its authored Terminate endpoint'}
        if($Automation.requiredPage -and !$progress.pages.ContainsKey($Automation.requiredPage)){throw "Required native branch missing: $($Automation.requiredPage)"}
        if($Automation.forbiddenPage -and $progress.pages.ContainsKey($Automation.forbiddenPage)){throw "Wrong native branch observed: $($Automation.forbiddenPage)"}
        if(!@(Get-ChildItem "$Output/captures" -Filter *.png).Count){throw 'No native window capture'}
    }
} catch {
    $metadata.failure=$true;$metadata.error=$_.Exception.Message;throw
} finally {
    if($driver){$driver.Dispose();$metadata.cursorRestored=$true}
    if($job){$job.Dispose()}
    if ($process -and !$process.HasExited) { $process.Kill($true); $process.WaitForExit() }
    if ($launcher -and !$launcher.HasExited) { $launcher.Kill($true); $launcher.WaitForExit() }
    if ($recorder) { $recorder.Dispose(); $recorder.Summary | ConvertTo-Json -Depth 6 | Set-Content "$Output/loopback.json" -Encoding utf8 }
    if ($stdout) { [IO.File]::WriteAllText("$Output/console.log", $stdout.GetAwaiter().GetResult()); [IO.File]::WriteAllText("$Output/stderr.log", $stderr.GetAwaiter().GetResult()) }
    if ($native -and (Test-Path "$native/save.dat")) { Copy-Item "$native/save.dat" "$Output/saves/save.dat" }
    if ($native) { Save-NativeLogEvidence $native $Output }
    if($nativeHandle){try{$metadata.exitCode=[NativeSmokeHost]::ExitCode($nativeHandle)}finally{[NativeSmokeHost]::Release($nativeHandle)}}
    if($progress){$metadata.tail=$progress.tail;$metadata.nativePages=@($progress.pages.Keys);$progress.timeline.ToArray()|ConvertTo-Json -Depth 6|Set-Content "$Output/native-timeline.json" -Encoding utf8}
    $metadata.endedUtc=[DateTime]::UtcNow.ToString('O'); $metadata.wallMs=$clock.ElapsedMilliseconds
    $metadata | ConvertTo-Json -Depth 8 | Set-Content "$Output/host.json" -Encoding utf8
    if($recorder){& "$PSScriptRoot/Summarize-Loopback.ps1" -Directory $Output}
    if ($process) { $process.Dispose() }; if ($launcher) { $launcher.Dispose() }
}
