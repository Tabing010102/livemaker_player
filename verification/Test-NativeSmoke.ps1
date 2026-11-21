#requires -Version 7.0
param([Parameter(Mandatory)][string]$Output,[string]$Compiler='C:\Program Files (x86)\Dev-Cpp\MinGW32\bin\gcc.exe')
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot;$Output=[IO.Path]::GetFullPath($Output)
if((Test-Path $Output) -and (Get-ChildItem $Output -Force)){throw 'Fresh self-test output required'}
New-Item -ItemType Directory -Force $Output,"$Output/tools"|Out-Null
foreach($name in 'Run-NativeSmoke.ps1','NativeSmokeHost.cs','NativeCapture.cs','NativeLog.ps1','Read-DialogPixels.ps1','native.le.config'){Copy-Item "$PSScriptRoot/$name" $Output}
Copy-Item "$repo/src/LiveMaker.Cli/bin/Debug/net10.0/*" "$Output/tools" -Recurse
& $Compiler -m32 -O2 -Wall -Wextra -Werror -mwindows -o "$Output/SmokeStub.exe" "$PSScriptRoot/native-log/SmokeStub.c"
if($LASTEXITCODE){throw 'Synthetic stub compilation failed'}
& dotnet "$Output/tools/lmplayer.dll" native-smoke fixture "$Output/fixture.dat"
if($LASTEXITCODE){throw 'Synthetic artifact fixture failed'}
$runs=@()
foreach($mode in 'complete','stopped','missing','crash','fastcrash','dialog','idle','busy','wait','close','tree','partial','tail','pollwait','pollonce','pollburst','pollwrong','pollreset','actions','title','title-white','title-once','limit','limit-crash','limit-dialog','limit-busy','limit-exit'){
    $game="$Output/games/$mode";New-Item -ItemType Directory -Force $game|Out-Null
    Copy-Item "$Output/SmokeStub.exe","$Output/fixture.dat" $game
    'not loaded by synthetic stand-in'|Set-Content "$game/LiveLog.dll"
    "[stub]`r`nmode=$mode"|Set-Content "$game/mode.ini" -Encoding ascii
    @{schema=1;scripts=@{'stub.lsb'=@(@{line=0;type='Calc'},@{line=1;type='PrevMenuNew'},@{line=2;type='Terminate'},@{line=3;type='Wait'},@{line=4;type='WhileInit'},@{line=4;type='While'},@{line=5;type='Wait'},@{line=6;type='Movie'});'idle.lsb'=@(@{line=0;type='If'});'wrong.lsb'=@(@{line=0;type='While'})}}|ConvertTo-Json -Depth 8|Set-Content "$game/command-map.json"
    $run=@{id=$mode;game="games/$mode";sweep=$false;estimateSeconds=3;limitSeconds=12;stallSeconds=6;end=@{page='stub.lsb';line=2;type='Terminate'};slots=@('GAMESAVEDATA0');images=@('save:smoke.gal');actions=@();closePrompt='Exit synthetic smoke?'}
    if($mode -in 'wait','partial'){$run.observeOnly=$true;$run.observeAnyWait=$true;$run.end=$null;$run.slots=@();$run.images=@()}
    if($mode.StartsWith('poll')){
        $run.observeOnly=$true;$run.end=$null;$run.slots=@();$run.images=@();$run.limitSeconds=6;$run.stallSeconds=5
        $run.observeCheckpoint=@{point=@{page='stub.lsb';line=4;type='While'};pages=@('stub.lsb','idle.lsb');hits=3;stableMs=1200}
    }
    if($mode -eq 'actions'){
        $run.stallSeconds=9
        $run.actions=@(@{kind='focus-away';page='stub.lsb';type='Wait';delayMs=0;durationMs=5000},@{kind='click';page='stub.lsb';type='Wait';delayMs=5200;x=120;y=100})
    }
    if($mode.StartsWith('title')){
        $run.closeAt=@{page='stub.lsb';line=5;type='Wait'};$run.visualReview='Title transition fixture';$run.limitSeconds=7;$run.stallSeconds=6
        $run.closeCheckpoint=@{point=$run.closeAt;pages=@('stub.lsb','idle.lsb');hits=3;stableMs=1200}
    }
    if($mode -eq 'close'){$run.closeAt=@{page='stub.lsb';line=3;type='Wait'}}
    if($mode -in 'tree','busy'){$run.limitSeconds=6;$run.stallSeconds=6}
    $runs+=@($run)
}
foreach($alias in @(@{id='limit-wrong';game='idle'},@{id='limit-improved';game='complete'})){
    $runs+=@(@{id=$alias.id;game="games/$($alias.game)";sweep=$false;estimateSeconds=3;limitSeconds=6;stallSeconds=3;end=@{page='stub.lsb';line=2;type='Terminate'};slots=@('GAMESAVEDATA0');images=@('save:smoke.gal');actions=@()})
}
foreach($r in $runs|Where-Object {$_.id.StartsWith('limit')}){
    $r.expectedNativeLimit=$true;$r.nativeLimit=@{id='synthetic-native-limit';kind='stall';point=@{page='stub.lsb';line=6;type='Movie'};evidence='Synthetic precise stall contract'}
    $r.limitSeconds=6;$r.stallSeconds=3
    if($r.id -eq 'limit-improved'){$r.limitSeconds=8;$r.stallSeconds=5}
}
$runs+=@(@{id='dependency';game='games/complete';sweep=$false;estimateSeconds=1;limitSeconds=5;stallSeconds=3;dependency='missing';inputSlots=@('GAMESAVEDATA0');end=@{page='stub.lsb';line=2;type='Terminate'};slots=@();images=@();actions=@()})
$runs+=@(@{id='human-dialog';game='games/dialog';sweep=$false;estimateSeconds=3;limitSeconds=12;stallSeconds=6;observeOnly=$true;expectedDialog=$true;dialogAt=@{page='stub.lsb';line=0;type='Calc'};slots=@();images=@();actions=@()})
foreach($required in @(@{id='callback-seen';line=0;type='Calc'},@{id='callback-missing';line=4;type='While'})){
    $runs+=@(@{id=$required.id;game='games/complete';sweep=$false;estimateSeconds=2;limitSeconds=8;stallSeconds=5;end=@{page='stub.lsb';line=2;type='Terminate'};slots=@();images=@();actions=@();requiredLogPoint=@{page='stub.lsb';line=$required.line;type=$required.type}})
}
foreach($branch in @(@{id='branch-correct';page='wrong.lsb'},@{id='branch-wrong';page='stub.lsb'})){
    $runs+=@(@{id=$branch.id;game='games/complete';sweep=$false;estimateSeconds=2;limitSeconds=8;stallSeconds=5;end=@{page='stub.lsb';line=2;type='Terminate'};slots=@();images=@();actions=@();forbiddenLogPage=$branch.page})
}
@{schema=1;stub=$true;runs=$runs}|ConvertTo-Json -Depth 15|Set-Content "$Output/smoke-manifest.json" -Encoding utf8
# Close stdin and run through the exact coordinator entry/Locale Emulator path.
function Run([string[]]$Arguments){
    $si=[Diagnostics.ProcessStartInfo]::new('pwsh');$si.UseShellExecute=$false;$si.RedirectStandardInput=$true
    foreach($a in @('-NoProfile','-File',"$Output/Run-NativeSmoke.ps1")+$Arguments){$si.ArgumentList.Add($a)}
    $p=[Diagnostics.Process]::Start($si);$p.StandardInput.Close();return $p
}
$p=Run @();try{if(!$p.WaitForExit(180000)){$p.Kill($true);throw 'Self-test host deadline'};if($p.ExitCode){throw 'Self-test runner failed'}}finally{$p.Dispose()}
$summary=Get-ChildItem $Output -Directory -Filter results-*|Sort-Object Name|Select-Object -Last 1
$result=Get-Content "$($summary.FullName)/summary.json" -Raw|ConvertFrom-Json
$expected=@{complete='complete';stopped='stopped';missing='stopped';crash='crash';fastcrash='crash';dialog='dialog';idle='stopped';busy='timeout';wait='stopped';close='complete';tree='timeout';dependency='stopped';'human-dialog'='stopped';partial='stopped';tail='complete';pollwait='stopped';pollonce='timeout';pollburst='timeout';pollwrong='timeout';pollreset='stopped';actions='complete';'callback-seen'='complete';'callback-missing'='stopped';title='complete';'title-white'='stopped';'title-once'='timeout';'branch-correct'='complete';'branch-wrong'='stopped';limit='expected-limit';'limit-crash'='crash';'limit-dialog'='dialog';'limit-busy'='timeout';'limit-exit'='stopped';'limit-wrong'='stopped';'limit-improved'='complete'}
if($result.runs.Count -ne $expected.Count){throw 'Self-test run count differs'}
foreach($r in $result.runs){if($r.status -ne $expected[$r.id]){throw "Classification $($r.id): $($r.status), expected $($expected[$r.id]); $($r.reason)"}}
$limit=@($result.runs|Where-Object id -eq limit)[0]
if(!$limit.nativeLimitMatched -or $limit.observedStatus -ne 'stopped' -or $limit.failure -or $result.expectedNativeLimitCount -ne 1){throw 'Expected native limit must preserve observation and not count as failure'}
foreach($id in 'limit-crash','limit-dialog','limit-busy','limit-exit','limit-wrong'){
    $r=@($result.runs|Where-Object id -eq $id)[0]
    if($r.nativeLimitMatched -or !$r.failure){throw "Native limit masked a different failure: $id"}
}
$improved=@($result.runs|Where-Object id -eq limit-improved)[0]
if($improved.nativeLimitMatched -or $improved.failure -or $improved.observedStatus -ne 'complete'){throw 'An improved native limit case must remain complete'}
if(@($result.runs|Where-Object id -eq missing)[0].missing.Count -ne 2){throw 'Missing artifact check failed'}
if(!@($result.runs|Where-Object id -eq wait)[0].expectedWait){throw 'Expected human checkpoint not distinguished'}
if(!@($result.runs|Where-Object id -eq human-dialog)[0].expectedWait){throw 'Expected human dialog not distinguished'}
if(!@($result.runs|Where-Object id -eq dependency)[0].missingInputs.Count){throw 'Dependency check failed'}
foreach($id in 'partial','pollwait','pollreset'){
    $r=@($result.runs|Where-Object id -eq $id)[0]
    if(!$r.expectedWait -or !$r.captures.Count){throw "Live log checkpoint not read: $id"}
    if($id.StartsWith('poll') -and ($r.checkpoint.hits -lt 3 -or $r.checkpoint.stableMs -lt 1200)){throw "Unstable polling checkpoint: $id"}
}
foreach($id in 'pollonce','pollburst','pollwrong'){if(@($result.runs|Where-Object id -eq $id)[0].expectedWait){throw "False polling checkpoint: $id"}}
if(@($result.runs|Where-Object id -eq partial)[0].tail.line -ne 3){throw 'Partial live line was not reassembled'}
if(@($result.runs|Where-Object id -eq tail)[0].tail.line -ne 2){throw 'Unterminated exit tail was not reread'}
if(!@($result.runs|Where-Object id -eq callback-seen)[0].requiredLogPointSeen -or @($result.runs|Where-Object id -eq callback-missing)[0].requiredLogPointSeen){throw 'Required native callback classification failed'}
foreach($id in 'title','title-white'){
    $r=@($result.runs|Where-Object id -eq $id)[0]
    if($r.visualSampleMs -lt 3500 -or $r.closeCheckpoint.stableMs -lt 1200 -or !$r.visualSampleCapture -or !(Test-Path $r.visualSampleCapture)){throw "Premature/missing stable title sample: $id"}
}
if(@($result.runs|Where-Object id -eq title-white)[0].nonWhiteSamples -ne 0){throw 'Persistent white title was not rejected'}
if(@($result.runs|Where-Object id -eq title-once)[0].visualSampleCapture){throw 'Unstable title was sampled'}
if(@($result.runs|Where-Object id -eq branch-correct)[0].forbiddenLogPageSeen -or !@($result.runs|Where-Object id -eq branch-wrong)[0].forbiddenLogPageSeen){throw 'Native branch classification failed'}
if(@($result.runs|Where-Object id -eq pollreset)[0].checkpoint.startMs -lt 1400){throw 'Leaving allowed pages did not reset the checkpoint'}
$inputRun=@($result.runs|Where-Object id -eq actions)[0];$away=$inputRun.actions[0];$click=$inputRun.actions[1]
if($inputRun.actions.Count -ne 2 -or !$away.simulated -or !$click.simulated -or !$inputRun.cursorRestored){throw 'Simulated input/cleanup incomplete'}
if($away.backMs-$away.awayMs -lt 5000 -or $click.moveMs -lt $away.backMs -or $click.downMs-$click.moveMs -lt 120 -or $click.upMs-$click.downMs -lt 100){throw 'Focus/hover/hold timing violated'}
Add-Type -Path "$Output/NativeCapture.cs","$Output/NativeSmokeHost.cs"
if([NativeSmokeHost]::ProcessesUnder("$Output/work").Count){throw 'Residual fixture processes'}
# Verify abrupt host death closes the job and both the stand-in and its child.
$p=Run @('-Only','tree','-GlobalSeconds','30')
try{
    $deadline=[Diagnostics.Stopwatch]::StartNew();$count=0
    while($deadline.Elapsed.TotalSeconds -lt 8){$owned=@([NativeSmokeHost]::ProcessesUnder("$Output/work"));$count=$owned.Count;foreach($item in $owned){$item.Dispose()};if($count -ge 2){break};Start-Sleep -Milliseconds 100}
    if($count -lt 2){throw 'Stand-in child process was not observed'}
    $p.Kill();$p.WaitForExit()
}finally{if(!$p.HasExited){$p.Kill()};$p.Dispose()}
Start-Sleep -Milliseconds 700
if([NativeSmokeHost]::ProcessesUnder("$Output/work").Count){throw 'Job did not clean processes after host death'}
# Start a stale image outside the job, then prove next invocation's path-scoped cleanup removes it.
$stale=Start-Process "$Output/work/tree/SmokeStub.exe" -ArgumentList child -WorkingDirectory "$Output/work/tree" -PassThru
$p=Run @('-Only','complete','-GlobalSeconds','1')
try{$p.WaitForExit();if($p.ExitCode){throw 'Global deadline run failed'}}finally{$p.Dispose()}
$latest=Get-ChildItem $Output -Directory -Filter results-*|Sort-Object Name|Select-Object -Last 1
$global=Get-Content "$($latest.FullName)/summary.json" -Raw|ConvertFrom-Json
if($global.runs[0].status -ne 'timeout'){throw 'Global deadline did not classify timeout'}
if(!$stale.WaitForExit(3000)){$stale.Kill();throw 'Startup stale image cleanup failed'};$stale.Dispose()
if([NativeSmokeHost]::ProcessesUnder("$Output/work").Count){throw 'Residual after stale/global test'}
@{passed=$true;classifications=$expected;stdinClosed=$true;heldAppendLog=$true;partialLine=$true;exitTail=$true;pollingNegativeCases=$true;titleTransition=$true;nativeBranchChecks=$true;preciseNativeLimits=$true;simulatedDeviceTiming=$true;jobHostDeath=$true;staleCleanup=$true;globalDeadline=$true;nativeExecuted=$false;fixtureSha256=(Get-FileHash "$Output/SmokeStub.exe").Hash;summary=$summary.FullName}|ConvertTo-Json -Depth 8|Set-Content "$Output/self-test.json"
Write-Host "Synthetic native runner tests passed: $Output"
