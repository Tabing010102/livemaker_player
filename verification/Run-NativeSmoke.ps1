#requires -Version 7.0
param(
    [string[]]$Only=@(), [switch]$Sweep, [switch]$DryRun,
    [ValidateRange(1,3600)][int]$GlobalSeconds=480,
    [string]$LocaleEmulator='C:\Program Files (x86)\Locale.Emulator\LEProc.exe'
)
$ErrorActionPreference='Stop'
$pack=[IO.Path]::GetFullPath($PSScriptRoot)
$manifest=Get-Content "$pack/smoke-manifest.json" -Raw|ConvertFrom-Json -AsHashtable
$out="$pack/results-$(Get-Date -Format yyyyMMdd-HHmmssfff)"
$work="$pack/work"
New-Item -ItemType Directory -Force $out,$work|Out-Null
$clock=[Diagnostics.Stopwatch]::StartNew()
$results=[Collections.Generic.List[object]]::new()
$job=$null;$lock=$null
function Json($Path,$Value){$Value|ConvertTo-Json -Depth 30|Set-Content "$Path.new" -Encoding utf8;Move-Item "$Path.new" $Path -Force}
function Summary {
    $summary=@{schema=1;dryRun=[bool]$DryRun;sweep=[bool]$Sweep;totalMs=$clock.ElapsedMilliseconds;globalSeconds=$GlobalSeconds;runs=@($results.ToArray());
        completeCount=@($results|Where-Object status -eq complete).Count;expectedWaitCount=@($results|Where-Object expectedWait).Count;
        expectedNativeLimitCount=@($results|Where-Object nativeLimitMatched).Count;failureCount=@($results|Where-Object failure).Count}
    Json "$out/summary.json" $summary
    @("Native smoke: dryRun=$DryRun sweep=$Sweep total=$([math]::Round($clock.Elapsed.TotalSeconds,1))s complete=$($summary.completeCount) expectedWait=$($summary.expectedWaitCount) expectedLimit=$($summary.expectedNativeLimitCount) failures=$($summary.failureCount)",@($results|ForEach-Object {
         "$($_.id): $($_.status) $([math]::Round($_.wallMs/1000,1))s exit=$($_.exitCode) attempts=$($_.launchAttempts) launchFailures=$(@($_.launchFailures).Count) tail=$($_.tail.page):$($_.tail.line) $($_.reason) missing=$($_.missing -join ',')"
    }))|Set-Content "$out/summary.txt" -Encoding utf8
}
function Matches($Tail,$Point) { return $Point -and $Tail -and $Tail.page -eq $Point.page -and [int]$Tail.line -eq [int]$Point.line -and $Tail.type -eq $Point.type }
function Checkpoint-Hit($Tail,$Point) { return $Point -and $Tail -and $Tail.page -eq $Point.page -and [int]$Tail.line -eq [int]$Point.line -and $Point.type -in ($Tail.type -split ',') }
function Inventory($Save) {
    if(!(Test-Path $Save)){return @()}
    $inventory="$Save.inventory.json";$toolJob=$null;$toolProcess=$null
    try {
        $toolJob=[NativeSmokeJob]::new()
        $toolProcess=$toolJob.Launch((Get-Command dotnet -CommandType Application).Source,('"'+"$pack/tools/lmplayer.dll"+'" native-smoke inventory "'+$Save+'" "'+$inventory+'"'),$pack)
        if(!$toolProcess.WaitForExit(10000)){throw 'Save inventory deadline'}
        if($toolProcess.ExitCode){throw "Save inventory failed: exit=$($toolProcess.ExitCode)"}
        return @(Get-Content $inventory -Raw|ConvertFrom-Json)
    } finally {if($toolJob){$toolJob.Dispose()};if($toolProcess){$toolProcess.Dispose()}}
}
function Stop-Work {
    foreach($p in [NativeSmokeHost]::ProcessesUnder($work)) {try {if(!$p.HasExited){$p.Kill($true);$p.WaitForExit(3000)|Out-Null}}finally{$p.Dispose()}}
}
function Read-FrameEvidence($Save,$Directory,$Game,$Canvas) {
    if(!(Test-Path $Save)){return @{present=$false;frameVisible=$false}}
    $toolJob=$null;$toolProcess=$null
    try {
        $toolJob=[NativeSmokeJob]::new()
        $argsText=if($Canvas){'portrait "'+$Save+'" "'+$Game+'" "'+$Canvas+'" "'+$Directory+'"'}else{'frames "'+$Save+'" "'+$Directory+'"'}
        $toolProcess=$toolJob.Launch((Get-Command dotnet -CommandType Application).Source,('"'+"$pack/tools/lmplayer.dll"+'" native-smoke '+$argsText),$pack)
        if(!$toolProcess.WaitForExit(15000) -or $toolProcess.ExitCode){throw 'Native frame inspection failed'}
        $report=if($Canvas){'portrait.json'}else{'frames.json'}
        return Get-Content (Join-Path $Directory $report) -Raw|ConvertFrom-Json -AsHashtable
    } finally {if($toolJob){$toolJob.Dispose()};if($toolProcess){$toolProcess.Dispose()}}
}
try {
    $lock=[IO.File]::Open("$work/runner.lock",'OpenOrCreate','ReadWrite','None')
    $ids=@($Only|ForEach-Object {$_.Split(',')}|Where-Object {$_})
    $all=@{};foreach($r in $manifest.runs){if($all.ContainsKey($r.id)){throw "Duplicate id: $($r.id)"};$all[$r.id]=$r}
    $selected=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    function Select-Run($Id) {
        if(!$all.ContainsKey($Id)){throw "Unknown smoke id: $Id"}
        if($selected.Add($Id) -and $all[$Id].dependency){Select-Run $all[$Id].dependency}
    }
    if($ids.Count){foreach($id in $ids){Select-Run $id}}else{foreach($r in $manifest.runs){if(!$r.onlyExplicit -and [bool]$r.sweep -eq [bool]$Sweep){Select-Run $r.id}}}
    $plan=@($manifest.runs|Where-Object {$selected.Contains($_.id)})
    # DryRun validates the full plan and attachments, and never loads Win32 input/capture helpers or starts a process.
    foreach($r in $plan){
        foreach($file in @($(if($manifest.stub){'SmokeStub.exe'}else{'Verify.exe'}),'LiveLog.dll','command-map.json')){
            if(!(Test-Path "$pack/$($r.game)/$file")){throw "Missing $($r.id) attachment: $file"}
        }
        if($r.limitSeconds -le 0 -or $r.stallSeconds -le 0 -or $r.stallSeconds -gt $r.limitSeconds){throw "Invalid deadlines: $($r.id)"}
        if(!$r.end -and !$r.observeOnly){throw "Missing endpoint: $($r.id)"}
        if($r.expectedNativeLimit -and ($r.nativeLimit.kind -notin @('stall','wmp-child-click') -or !$r.nativeLimit.point -or !$r.nativeLimit.evidence)){throw "Missing precise native-limit contract: $($r.id)"}
    }
    if(!$DryRun){
        if(!(Test-Path $LocaleEmulator)){throw 'Locale Emulator not found.'}
        Add-Type -Path "$pack/NativeCapture.cs","$pack/NativeSmokeHost.cs"
        [Text.Encoding]::RegisterProvider([Text.CodePagesEncodingProvider]::Instance)
        . "$pack/NativeLog.ps1"
        Stop-Work
    }
    foreach($r in $plan){
        $start=$clock.ElapsedMilliseconds;$dir="$out/$($r.id)";$native="$work/$($r.id)"
        New-Item -ItemType Directory -Force "$dir/captures","$dir/saves"|Out-Null
        $result=[ordered]@{id=$r.id;status='stopped';reason='';wallMs=0;exitCode=$null;tail=$null;missing=@();missingInputs=@();dialogs=@();captures=@();launchAttempts=0;launchFailures=@();actions=@();expectedEnd=$r.end;estimateSeconds=$r.estimateSeconds;expectedWait=$false;visualReview=$r.visualReview;requiredLogPointSeen=$false;requiredLogPointsSeen=@();forbiddenLogPageSeen=$false;
            expectedNativeLimit=[bool]$r.expectedNativeLimit;nativeLimitMatched=$false;observedStatus=$null;stopKind='';failure=$false}
        $process=$null;$launcher=$null;$job=$null;$map=$null;$last=$null;$closed=$false;$closedAt=$null;$readyAt=$null;$forced=$false;$nativeHandle=0;$driver=$null
        try {
            if($DryRun){$result.status='dry-run';$result.reason='Plan and attachments validated; no processes started.';continue}
            if($clock.Elapsed.TotalSeconds -ge $GlobalSeconds){$result.status='timeout';$result.reason='Global deadline before launch';continue}
            if(Test-Path $native){Remove-Item $native -Recurse -Force}
            Copy-Item "$pack/$($r.game)" $native -Recurse
            if($r.seed){Copy-Item "$pack/$($r.seed)" "$native/save.dat";Copy-Item "$pack/$($r.seed)" "$dir/imported-save.dat"}
            if($r.dependency){
                $save="$out/$($r.dependency)/saves/save.dat"
                $inventory=Inventory $save
                $result.missingInputs=@($r.inputSlots|Where-Object {$_ -notin $inventory})
                if($result.missingInputs.Count){$result.reason="Missing native dependency $($r.dependency)";continue}
                Copy-Item $save "$native/save.dat";Copy-Item $save "$dir/imported-save.dat"
            }
            $exe=Join-Path $native $(if($manifest.stub){'SmokeStub.exe'}else{'Verify.exe'})
            Copy-Item "$pack/native.le.config" "$exe.le.config"
            if($r.ini){$r.ini|Set-Content "$native/game.ini" -Encoding ascii}
            $scripts=(Get-Content "$native/command-map.json" -Raw|ConvertFrom-Json -AsHashtable).scripts
            # Polling pages can emit thousands of lines/second. Index once rather than running
            # a Where-Object pipeline over the entire page for every appended line.
            $map=@{}
            foreach($entry in $scripts.GetEnumerator()){
                foreach($row in $entry.Value){
                    $key="$($entry.Key)|$($row.line)"
                    if($map.ContainsKey($key)){$map[$key]+=','+$row.type}else{$map[$key]=[string]$row.type}
                }
            }
            $result.launchAttempts++
            $job=[NativeSmokeJob]::new()
            $oldHost=$env:LM_PROBE_HOST_PID
            try{$env:LM_PROBE_HOST_PID="$PID";$launcher=$job.Launch($LocaleEmulator,('-run "'+$exe+'"'),$native)}finally{$env:LM_PROBE_HOST_PID=$oldHost}
            $progressAt=$clock.ElapsedMilliseconds;$captureAt=-1000;$lastSize=-1;$logRest=[byte[]]::new(0);$actions=@{};$seen=@{};$dialogs=@{};$pending=$null
            $checkpointStart=$null;$checkpointHits=0;$checkpointLast=0
            $requiredPoints=@()
            if($r.requiredLogPoint){$requiredPoints+=@(@{id='required';point=$r.requiredLogPoint})}
            foreach($required in @($r.requiredLogPoints)){
                if($required -and $required.point){$requiredPoints+=@(@{id=[string]$required.id;point=$required.point})}
            }
            $sampleAt=$null
            $checkpoint=if($r.closeCheckpoint){$r.closeCheckpoint}elseif($r.actionCheckpoint){$r.actionCheckpoint}else{$r.observeCheckpoint}
            if($r.actions.Count){$driver=[NativeSmokeInput]::new([bool]$manifest.stub)}
            while($true){
                $now=$clock.ElapsedMilliseconds;$elapsed=$now-$start
                if(!$nativeHandle -and (Test-Path "$native/probe-process.json")){
                    $published=Get-Content "$native/probe-process.json" -Raw|ConvertFrom-Json
                    if($published.receiverPid -eq $PID){$nativeHandle=[long]$published.handle}
                }
                if(!$process){
                    foreach($p in [NativeSmokeHost]::ProcessesUnder($native)){
                        if(!$process -and $p.MainModule.FileName -eq $exe){$process=$p}else{$p.Dispose()}
                    }
                }
                $log="$native/dbglog.txt"
                if(Test-Path $log){
                    # LiveLog keeps dbglog.txt open with FILE_APPEND_DATA, so readers must share write access.
                    # Only appended bytes are decoded; an unfinished trailing line waits for the next poll.
                    $lines=$null
                    try{
                        $fs=[IO.FileStream]::new($log,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)
                        try{
                            $size=$fs.Length
                            if($size -gt $lastSize){
                                $from=[Math]::Max(0,$lastSize);$null=$fs.Seek($from,[IO.SeekOrigin]::Begin)
                                $chunk=[byte[]]::new($size-$from);$got=0
                                while($got -lt $chunk.Length){$count=$fs.Read($chunk,$got,$chunk.Length-$got);if($count -le 0){break};$got+=$count}
                                $lastSize=$from+$got;$progressAt=$now
                                $buffer=[byte[]]::new($logRest.Length+$got)
                                [Array]::Copy($logRest,0,$buffer,0,$logRest.Length);[Array]::Copy($chunk,0,$buffer,$logRest.Length,$got)
                                $cut=[Array]::LastIndexOf($buffer,[byte]10)
                                if($cut -ge 0){
                                    $lines=[Text.Encoding]::GetEncoding(932).GetString($buffer,0,$cut+1) -split "`r?`n"
                                    $logRest=[byte[]]::new($buffer.Length-$cut-1);[Array]::Copy($buffer,$cut+1,$logRest,0,$logRest.Length)
                                }else{$logRest=$buffer}
                            }
                        }finally{$fs.Dispose()}
                    }catch [IO.IOException]{$lines=$null}
                    if($null -ne $lines){
                        foreach($line in $lines){
                            if($line -match '^[0-9A-Fa-f]{8} : (?:<Event>)?(.+)\((\d+)\)$'){
                                $page=$Matches[1];$n=[int]$Matches[2]
                                $last=@{page=$page;line=$n;type=$map["$page|$n"];raw=$line}
                                 foreach($type in ($last.type -split ',')){
                                     $key="$page|$type";if(!$seen.ContainsKey($key)){$seen[$key]=$now}
                                     $lineKey="$key|$n";if(!$seen.ContainsKey($lineKey)){$seen[$lineKey]=$now}
                                 }
                                 if($null -eq $sampleAt -and (Checkpoint-Hit $last $r.captureAt)){$sampleAt=$now}
                                if((Matches $last $r.closeAt) -and $null -eq $readyAt){$readyAt=$now}
                                if(Checkpoint-Hit $last $r.requiredLogPoint){$result.requiredLogPointSeen=$true}
                                foreach($required in $requiredPoints){
                                    if(Checkpoint-Hit $last $required.point -and $required.id -notin @($result.requiredLogPointsSeen)){$result.requiredLogPointsSeen+=@($required.id)}
                                }
                                if($r.forbiddenLogPage -and $page -eq $r.forbiddenLogPage){$result.forbiddenLogPageSeen=$true}
                                if($checkpoint){
                                    if($page -notin $checkpoint.pages){$checkpointStart=$null;$checkpointHits=0}
                                    elseif(Checkpoint-Hit $last $checkpoint.point){
                                        if($null -eq $checkpointStart){$checkpointStart=$now};$checkpointHits++;$checkpointLast=$now
                                    }
                                }
                            }
                        }
                    }
                }
                if($nativeHandle -and [NativeSmokeHost]::Exited($nativeHandle)){$result.exitCode=[NativeSmokeHost]::ExitCode($nativeHandle);break}
                if($process -and $process.HasExited){$result.exitCode=$process.ExitCode;break}
                if(!$process -and !$nativeHandle -and !(Test-Path $log) -and $launcher.HasExited -and $launcher.ExitCode -ne 0){
                    # Retry a failed LEProc only when no target process or LiveLog was observed.
                    $result.launchFailures+=@(@{attempt=$result.launchAttempts;exitCode=$launcher.ExitCode;elapsedMs=$elapsed})
                    if($result.launchFailures.Count -ge 3){$result.status='crash';$result.reason='Locale Emulator failed before native startup';$forced=$true;break}
                    $job.Dispose();$launcher.WaitForExit();$launcher.Dispose();$result.launchAttempts++;$job=[NativeSmokeJob]::new()
                    $oldHost=$env:LM_PROBE_HOST_PID
                    try{$env:LM_PROBE_HOST_PID="$PID";$launcher=$job.Launch($LocaleEmulator,('-run "'+$exe+'"'),$native)}finally{$env:LM_PROBE_HOST_PID=$oldHost}
                }
                if($clock.Elapsed.TotalSeconds -ge $GlobalSeconds -or $elapsed -ge $r.limitSeconds*1000){$result.status='timeout';$result.reason='Per-run/global deadline';$forced=$true;break}
                if($process){
                    $window=[NativeCapture]::GameWindow($process.Id)
                    foreach($d in [NativeSmokeHost]::Dialogs($process.Id)){
                        $key="$($d.Handle)|$($d.Title)|$($d.Text)"
                        if(!$dialogs.ContainsKey($key)){
                            $png="$dir/captures/dialog-$elapsed.png";try{[IO.File]::WriteAllBytes($png,[NativeCapture]::CaptureWindow([IntPtr]$d.Handle))}catch{$png=$null}
                             $body=Get-NativeDialogBody $d $png $native
                             $expected=$closed -and $r.closePrompt -and $body.text.Contains($r.closePrompt)
                             $record=@{class=$d.Class;title=$d.Title;text=$body.text;textSource=$body.source;staticTexts=$d.StaticTexts;buttons=@($d.Buttons|ForEach-Object {@{id=$_.Id;text=$_.Text}});capture=$png;expectedClose=[bool]$expected}
                            $result.dialogs+=@($record);$dialogs[$key]=$true
                            if($expected){
                                $button=@($d.Buttons|Where-Object {$_.Id -in 1,6}|Select-Object -First 1)
                                if(!$button.Count){$result.status='dialog';$result.reason='Close prompt has no recognized Yes/OK button';$forced=$true;break}
                                [NativeSmokeHost]::Press($button[0].Handle)
                            }else{
                                $result.status='dialog';$result.reason='Unexpected dialog'
                                if($r.expectedDialog -and (Matches $last $r.dialogAt)){$result.status='stopped';$result.reason='Expected human-dialog checkpoint';$result.expectedWait=$true}
                                $forced=$true;break
                            }
                        }
                    }
                    if($forced){break}
                    if($window -ne 0 -and $now-$captureAt -ge 500){
                        try{$png="$dir/captures/$('{0:D8}' -f $elapsed).png";[IO.File]::WriteAllBytes($png,[NativeCapture]::CaptureWindow($window));$result.captures+=@($png)}catch{ }
                        $captureAt=$now
                    }
                     if($window -ne 0 -and $null -ne $sampleAt -and $now-$sampleAt -ge 100 -and !$result.pointCapture){
                         $png="$dir/captures/endpoint.png";[IO.File]::WriteAllBytes($png,[NativeCapture]::CaptureWindow($window));$result.pointCapture=$png;$result.captures+=@($png)
                         if($r.portraitExpectation){$canvas="$dir/captures/endpoint-canvas.png";[IO.File]::WriteAllBytes($canvas,[NativeCapture]::Capture([NativeSmokeInput]::GamePanel($window)));$result.canvasCapture=$canvas}
                    }
                    if($r.observeOnly -and $last.type -eq 'Wait' -and ($r.observeAnyWait -or $last.page -eq $r.observePage) -and $now-$progressAt -gt 1200){
                        $result.reason='Expected human-input checkpoint';$result.expectedWait=$true;$forced=$true;break
                    }
                    $checkpointReady=$checkpoint -and $checkpointHits -ge $checkpoint.hits -and $null -ne $checkpointStart -and $checkpointLast-$checkpointStart -ge $checkpoint.stableMs -and $now-$checkpointLast -le 1200 -and $result.captures.Count
                    if($r.observeOnly -and $checkpointReady){
                        $result.reason='Expected polling-input checkpoint';$result.expectedWait=$true;$result.checkpoint=@{hits=$checkpointHits;stableMs=$checkpointLast-$checkpointStart;startMs=$checkpointStart-$start;point=$checkpoint.point};$forced=$true;break
                    }
                    if($driver){$driver.Pump()}
                    if($pending -and $now -ge $pending.at){
                        switch($pending.phase){
                             'hover' {
                                 if($pending.captureHover){$png="$dir/captures/hover-before-down.png";[IO.File]::WriteAllBytes($png,[NativeCapture]::CaptureWindow($window));$result.captures+=@($png)}
                                $driver.Down($window)
                                if($manifest.stub){
                                    $pending.record.downWindowClass='<simulated>';$pending.record.downWindowTitle='';$pending.record.downWindowProcessId=0;$pending.record.downWindowBelongsToGame=$true
                                }else{
                                    $hit=[NativeCapture]::WindowAtScreenPoint([int]$pending.record.screenX,[int]$pending.record.screenY)
                                    $pending.record.downWindowClass=$hit.ClassName;$pending.record.downWindowTitle=$hit.Title;$pending.record.downWindowProcessId=$hit.ProcessId
                                    $pending.record.downWindowBelongsToGame=($process -and $hit.ProcessId -eq [uint32]$process.Id)
                                }
                                $stamp=$clock.ElapsedMilliseconds;$pending.phase='down';$pending.at=$stamp+100;$pending.record.downMs=$stamp-$start
                            }
                            'down' {$driver.Up();$pending.record.upMs=$clock.ElapsedMilliseconds-$start;$pending=$null}
                             'away' {$driver.Back($window);$pending.record.backMs=$clock.ElapsedMilliseconds-$start;$pending=$null}
                             'control' {$driver.ControlUp();$pending.record.upMs=$clock.ElapsedMilliseconds-$start;$pending=$null}
                        }
                    }
                    for($i=0;$i -lt $r.actions.Count;$i++){
                         $a=$r.actions[$i];$key="$($a.page)|$($a.type)"
                         if($null -ne $a.line){$key+="|$($a.line)"}
                         if($a.afterCheckpoint -and !$checkpointReady){continue}
                         if(!$actions.ContainsKey($i) -and $seen.ContainsKey($key) -and $now-$seen[$key] -ge $a.delayMs -and $window -ne 0 -and !$pending){
                             if($a.afterCheckpoint){
                                 $png="$dir/captures/before-selection.png";[IO.File]::WriteAllBytes($png,[NativeCapture]::CaptureWindow($window));$result.captures+=@($png)
                                 $result.actionCheckpoint=@{hits=$checkpointHits;stableMs=$checkpointLast-$checkpointStart;point=$checkpoint.point;capture=$png}
                             }
                            $record=@{kind=$a.kind;startMs=$now-$start;simulated=[bool]$manifest.stub}
                             if($a.kind -eq 'focus-away'){$driver.Focus($window);$driver.Away();$stamp=$clock.ElapsedMilliseconds;$record.awayMs=$stamp-$start;$pending=@{phase='away';at=$stamp+$a.durationMs;record=$record}}
                             elseif($a.kind -eq 'hold-control'){$driver.Focus($window);$driver.ControlDown();$stamp=$clock.ElapsedMilliseconds;$record.downMs=$stamp-$start;$pending=@{phase='control';at=$stamp+$a.durationMs;record=$record}}
                             else{$point=$driver.Move($window,$a.x,$a.y,($r.logicalWidth ?? 640),($r.logicalHeight ?? 480),$true);$stamp=$clock.ElapsedMilliseconds;$record.target=$point;$record.moveMs=$stamp-$start;$record.screenX=$point.X;$record.screenY=$point.Y;$pending=@{phase='hover';at=$stamp+($a.hoverMs ?? 120);record=$record;captureHover=[bool]$a.hoverMs}}
                            $result.actions+=@($record);$actions[$i]=$true
                        }
                    }
                    $closeReady=if($r.closeCheckpoint){$checkpointReady}else{$null -ne $readyAt -and $now-$readyAt -ge 1000*[math]::Max(1,$r.minimumCaptureSeconds)}
                    if(!$closed -and $window -ne 0 -and $closeReady){
                        if($r.closeCheckpoint){$result.closeCheckpoint=@{hits=$checkpointHits;stableMs=$checkpointLast-$checkpointStart;startMs=$checkpointStart-$start;point=$checkpoint.point}}
                        if($r.visualReview){
                            $png="$dir/captures/title-ready.png";[IO.File]::WriteAllBytes($png,[NativeCapture]::CaptureWindow($window));$result.captures+=@($png)
                            $result.visualSampleCapture=$png;$result.visualSampleMs=$clock.ElapsedMilliseconds-$start
                            $result.nonWhiteSamples=[NativeSmokeHost]::NonWhiteSamples($window)
                        }
                        [NativeSmokeHost]::Close($window);$closed=$true;$closedAt=$now
                    }
                }
                if($closed -and $now-$closedAt -gt 5000){$result.reason='Close request did not exit';$forced=$true;break}
                if(!$closed -and $last -and $now-$progressAt -ge $r.stallSeconds*1000){$result.reason='No new LiveLog lines before expected endpoint';$result.stopKind='stall';$result.stalledMs=$now-$progressAt;$forced=$true;break}
                Start-Sleep -Milliseconds 80
            }
        }catch{$result.reason=$_.Exception.Message;$result.status='stopped';$result.error=$_.ScriptStackTrace}
        finally {
            if($driver){try{$driver.Dispose();$result.cursorRestored=$true}catch{$result.inputCleanupError=$_.Exception.Message}}
            if($job){$job.Dispose()}
            # Job termination is asynchronous; wait for the launcher before the next run.
            if($launcher){try{if(!$launcher.WaitForExit(3000)){$launcher.Kill($true);$launcher.WaitForExit(1000)|Out-Null};$result.launcherExitCode=$launcher.ExitCode}catch{$result.launcherError=$_.Exception.Message}}
            if(!$DryRun){
                Stop-Work
                if($process){try{if($process.WaitForExit(3000)){$result.exitCode=$process.ExitCode}}catch{}}
                if($nativeHandle){try{if([NativeSmokeHost]::Exited($nativeHandle)){$result.exitCode=[NativeSmokeHost]::ExitCode($nativeHandle)}}finally{[NativeSmokeHost]::Release($nativeHandle)}}
                if(Test-Path "$native/save.dat"){Copy-Item "$native/save.dat" "$dir/saves/save.dat" -Force}
                if(Test-Path $native){Save-NativeLogEvidence $native $dir}
                foreach($file in 'liveplay.log','error.log'){if(Test-Path "$native/$file"){Copy-Item "$native/$file" $dir}}
                # The final command may be written after the last poll; take the tail from the complete log.
                if($map -and (Test-Path "$native/dbglog.txt")){
                    try{
                        $fs=[IO.FileStream]::new("$native/dbglog.txt",[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)
                        try{$tailLines=[IO.StreamReader]::new($fs,[Text.Encoding]::GetEncoding(932)).ReadToEnd() -split "`r?`n"}finally{$fs.Dispose()}
                        $finalTail=$false
                        for($k=$tailLines.Count-1;$k -ge 0;$k--){
                            if($tailLines[$k] -match '^[0-9A-Fa-f]{8} : (?:<Event>)?(.+)\((\d+)\)$'){
                                $page=$Matches[1];$n=[int]$Matches[2]
                                $tailPoint=@{page=$page;line=$n;type=$map["$page|$n"];raw=$tailLines[$k]}
                                if(!$finalTail){$last=$tailPoint;$finalTail=$true}
                                if(Checkpoint-Hit $tailPoint $r.requiredLogPoint){$result.requiredLogPointSeen=$true}
                                foreach($required in $requiredPoints){
                                    if(Checkpoint-Hit $tailPoint $required.point -and $required.id -notin @($result.requiredLogPointsSeen)){$result.requiredLogPointsSeen+=@($required.id)}
                                }
                                if($r.forbiddenLogPage -and $page -eq $r.forbiddenLogPage){$result.forbiddenLogPageSeen=$true}
                                $allRequiredSeen=!$requiredPoints.Count -or (@($requiredPoints|Where-Object {$_.id -notin @($result.requiredLogPointsSeen)}).Count -eq 0)
                                if(!$r.forbiddenLogPage -and $allRequiredSeen){break}
                            }
                        }
                    }catch [IO.IOException]{$result.tailReadError=$_.Exception.Message}
                }
                $result.tail=$last
                try{$inventory=Inventory "$dir/saves/save.dat";$result.missing=@(@($r.slots)+@($r.images)|Where-Object {$_ -notin $inventory})}catch{$result.missing=@(@($r.slots)+@($r.images));$result.inventoryError=$_.Exception.Message}
                if($null -ne $r.expectedBNotifications -and !$result.missing.Count){
                    try{
                        if(!('LiveMaker.Core.Formats.SaveDat.SaveDatFile' -as [type])){Add-Type -Path "$pack/tools/LiveMaker.Core.dll"}
                        $opt=[LiveMaker.Core.Formats.SaveDat.SaveReadOptions]@{ParseGames=$false}
                        $save=[LiveMaker.Core.Formats.SaveDat.SaveDatFile]::Read("$dir/saves/save.dat",$opt)
                        $slot=[LiveMaker.Core.Formats.SaveDat.SaveDataCodec]::ReadGame($save.Entries.Where({$_.Name -eq $r.slots[0]})[0].Data,$opt)
                        $result.inputEvents=$slot.Records('Variables').Where({$_.Text('Name') -eq 'vk_input_events'})[0].Record('Value').Records('Elements')[0].Text('Value')
                        $result.bNotifications=[regex]::Matches($result.inputEvents,':B:PR_ONNOTIFY:').Count
                    }catch{$result.inputEvidenceError=$_.Exception.Message}
                }
                if($r.video){try{$result.videoFrame=Read-FrameEvidence "$dir/saves/save.dat" "$dir/logical"}catch{$result.videoFrame=@{frameVisible=$false;error=$_.Exception.Message}}}
                if($r.portraitExpectation -and $result.canvasCapture){try{$result.portrait=Read-FrameEvidence "$dir/saves/save.dat" "$dir/logical" $exe $result.canvasCapture}catch{$result.portrait=@{observation='inconclusive';error=$_.Exception.Message}}}
                if(!$forced -and !$result.reason){
                    if($null -ne $result.exitCode -and $result.exitCode -ne 0){$result.status='crash';$result.reason='Nonzero native exit'}
                    elseif(!(Matches $last $r.end)){$result.reason='Exited before expected last command'}
                     elseif($result.missing.Count){$result.reason='Endpoint reached but required native artifacts missing'}
                     elseif($null -ne $r.expectedBNotifications -and ($result.inputEvidenceError -or $result.bNotifications -ne $r.expectedBNotifications)){$result.reason='Saved B notifications do not match the click contract'}
                    elseif($requiredPoints.Count -and (@($requiredPoints|Where-Object {$_.id -notin @($result.requiredLogPointsSeen)}).Count)){ $result.reason='Required native event callback was not observed' }
                    elseif($result.forbiddenLogPageSeen -and !$r.wmpClickProbe){$result.reason='Unexpected native branch: '+$r.forbiddenLogPage}
                    elseif($r.closeCheckpoint -and !$result.closeCheckpoint){$result.reason='Exited before the stable title checkpoint'}
                    elseif($r.actionCheckpoint -and !$result.actionCheckpoint){$result.reason='Selection did not start at the stable menu checkpoint'}
                     elseif($r.captureAt -and !$result.pointCapture){$result.reason='Missing endpoint window capture'}
                     elseif($r.portraitExpectation -and $result.portrait.observation -ne $r.portraitExpectation){$result.reason='Portrait contract failed: expected '+$r.portraitExpectation+'; inspect slot layers, logical GAL and endpoint canvas'}
                    elseif($r.requireVideoPixels -and !$result.videoFrame.frameVisible){$result.reason='Native save:smoke-video.gal has no usable video frame'}
                    elseif($r.visualReview -and $result.Contains('nonWhiteSamples') -and $result.nonWhiteSamples -lt 400){$result.reason='Title is blank/mostly white; visual reference rejected'}
                    elseif($result.exitCode -eq 0 -and !$result.missingInputs.Count -and $result.captures.Count){$result.status='complete'}
                    else{$result.reason='Exit/capture evidence incomplete'}
                }
            }
            $result.observedStatus=$result.status
            # Only the observed native signature is waived. Crashes, dialogs, unrecovered
            # launch failures, deadlines, wrong pages, missing inputs and incomplete post-Movie output remain failures.
            if(!$DryRun -and $r.expectedNativeLimit -and $r.nativeLimit.kind -eq 'stall' -and $result.status -eq 'stopped' -and
                $result.stopKind -eq 'stall' -and $result.stalledMs -ge $r.stallSeconds*1000 -and $forced -and
                (Matches $last $r.nativeLimit.point) -and $result.exitCode -eq 0 -and !$result.error -and
                !$result.inventoryError -and !$result.tailReadError -and !$result.launcherError -and !$result.inputCleanupError -and !$result.videoFrame.error -and
                !$result.dialogs.Count -and !$result.missingInputs.Count -and $result.captures.Count -and
                $result.missing.Count -eq (@($r.slots)+@($r.images)).Count){
                $result.status='expected-limit';$result.nativeLimitMatched=$true;$result.nativeLimit=$r.nativeLimit
            }
            if(!$DryRun -and $r.expectedNativeLimit -and $r.nativeLimit.kind -eq 'wmp-child-click' -and $result.status -eq 'complete' -and !$result.forbiddenLogPageSeen){
                $clickDelivered=@($result.actions|Where-Object {$_.kind -eq 'click' -and $_.downWindowBelongsToGame -and $_.downWindowClass}).Count -gt 0
                $cleanEvidence=$result.exitCode -eq 0 -and !$result.error -and !$result.inventoryError -and !$result.tailReadError -and !$result.launcherError -and !$result.inputCleanupError -and !$result.dialogs.Count -and !$result.missingInputs.Count
                if($clickDelivered -and $cleanEvidence){
                    $result.status='expected-limit';$result.nativeLimitMatched=$true;$result.nativeLimit=$r.nativeLimit
                }else{
                    $result.status='stopped';$result.reason=if(!$clickDelivered){'WMP click did not reach a window owned by the game process'}else{'WMP click evidence was incomplete'}
                }
            }
            $result.failure=!$DryRun -and $result.status -notin 'complete','expected-limit' -and !$result.expectedWait
            $result.wallMs=$clock.ElapsedMilliseconds-$start
            $results.Add($result);Json "$dir/result.json" $result;Summary
            Write-Host ("[{0}/{1}] {2}: {3} ({4:N1}s) {5}" -f $results.Count,$plan.Count,$r.id,$result.status,($result.wallMs/1000),$result.reason)
            if($process){$process.Dispose()};if($launcher){$launcher.Dispose()}
        }
    }
} finally {
    if($job){$job.Dispose()}
    if($lock -and !$DryRun -and ('NativeSmokeHost' -as [type])){Stop-Work}
    Summary
    if($lock){$lock.Dispose()}
    Write-Host "Results: $out"
}
