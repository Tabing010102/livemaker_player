#requires -Version 7.0
param([Parameter(Mandatory)][string]$Output,[string]$Compiler='C:\Program Files (x86)\Dev-Cpp\MinGW32\bin\gcc.exe')
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot;$Output=[IO.Path]::GetFullPath($Output)
if((Test-Path $Output) -and (Get-ChildItem $Output -Force)){throw 'Fresh self-test output required'}
New-Item -ItemType Directory -Force $Output,"$Output/tools"|Out-Null
foreach($name in 'Run-NativeSmoke.ps1','NativeSmokeHost.cs','NativeCapture.cs','NativeLog.ps1','native.le.config'){Copy-Item "$PSScriptRoot/$name" $Output}
Copy-Item "$repo/src/LiveMaker.Cli/bin/Debug/net10.0/*" "$Output/tools" -Recurse
& $Compiler -m32 -O2 -Wall -Wextra -Werror -mwindows -o "$Output/SmokeStub.exe" "$PSScriptRoot/native-log/SmokeStub.c"
if($LASTEXITCODE){throw 'Synthetic stub compilation failed'}
& dotnet "$Output/tools/lmplayer.dll" native-smoke fixture "$Output/fixture.dat"
if($LASTEXITCODE){throw 'Synthetic artifact fixture failed'}
$runs=@()
foreach($mode in 'complete','stopped','missing','crash','fastcrash','dialog','idle','busy','wait','close','tree'){
    $game="$Output/games/$mode";New-Item -ItemType Directory -Force $game|Out-Null
    Copy-Item "$Output/SmokeStub.exe","$Output/fixture.dat" $game
    'not loaded by synthetic stand-in'|Set-Content "$game/LiveLog.dll"
    "[stub]`r`nmode=$mode"|Set-Content "$game/mode.ini" -Encoding ascii
    @{schema=1;scripts=@{'stub.lsb'=@(@{line=0;type='Calc'},@{line=1;type='PrevMenuNew'},@{line=2;type='Terminate'},@{line=3;type='Wait'})}}|ConvertTo-Json -Depth 8|Set-Content "$game/command-map.json"
    $run=@{id=$mode;game="games/$mode";sweep=$false;estimateSeconds=3;limitSeconds=12;stallSeconds=6;end=@{page='stub.lsb';line=2;type='Terminate'};slots=@('GAMESAVEDATA0');images=@('save:smoke.gal');actions=@();closePrompt='Exit synthetic smoke?'}
    if($mode -eq 'wait'){$run.observeOnly=$true;$run.observeAnyWait=$true;$run.end=$null;$run.slots=@();$run.images=@()}
    if($mode -eq 'close'){$run.closeAt=@{page='stub.lsb';line=3;type='Wait'}}
    if($mode -in 'tree','busy'){$run.limitSeconds=6;$run.stallSeconds=6}
    $runs+=@($run)
}
$runs+=@(@{id='dependency';game='games/complete';sweep=$false;estimateSeconds=1;limitSeconds=5;stallSeconds=3;dependency='missing';inputSlots=@('GAMESAVEDATA0');end=@{page='stub.lsb';line=2;type='Terminate'};slots=@();images=@();actions=@()})
$runs+=@(@{id='human-dialog';game='games/dialog';sweep=$false;estimateSeconds=3;limitSeconds=12;stallSeconds=6;observeOnly=$true;expectedDialog=$true;dialogAt=@{page='stub.lsb';line=0;type='Calc'};slots=@();images=@();actions=@()})
@{schema=1;stub=$true;runs=$runs}|ConvertTo-Json -Depth 15|Set-Content "$Output/smoke-manifest.json" -Encoding utf8
# Close stdin and run through the exact coordinator entry/Locale Emulator path.
function Run([string[]]$Arguments){
    $si=[Diagnostics.ProcessStartInfo]::new('pwsh');$si.UseShellExecute=$false;$si.RedirectStandardInput=$true
    foreach($a in @('-NoProfile','-File',"$Output/Run-NativeSmoke.ps1")+$Arguments){$si.ArgumentList.Add($a)}
    $p=[Diagnostics.Process]::Start($si);$p.StandardInput.Close();return $p
}
$p=Run @();try{if(!$p.WaitForExit(90000)){$p.Kill($true);throw 'Self-test host deadline'};if($p.ExitCode){throw 'Self-test runner failed'}}finally{$p.Dispose()}
$summary=Get-ChildItem $Output -Directory -Filter results-*|Sort-Object Name|Select-Object -Last 1
$result=Get-Content "$($summary.FullName)/summary.json" -Raw|ConvertFrom-Json
$expected=@{complete='complete';stopped='stopped';missing='stopped';crash='crash';fastcrash='crash';dialog='dialog';idle='stopped';busy='timeout';wait='stopped';close='complete';tree='timeout';dependency='stopped';'human-dialog'='stopped'}
foreach($r in $result.runs){if($r.status -ne $expected[$r.id]){throw "Classification $($r.id): $($r.status), expected $($expected[$r.id]); $($r.reason)"}}
if(@($result.runs|Where-Object id -eq missing)[0].missing.Count -ne 2){throw 'Missing artifact check failed'}
if(!@($result.runs|Where-Object id -eq wait)[0].expectedWait){throw 'Expected human checkpoint not distinguished'}
if(!@($result.runs|Where-Object id -eq human-dialog)[0].expectedWait){throw 'Expected human dialog not distinguished'}
if(!@($result.runs|Where-Object id -eq dependency)[0].missingInputs.Count){throw 'Dependency check failed'}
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
@{passed=$true;classifications=$expected;stdinClosed=$true;jobHostDeath=$true;staleCleanup=$true;globalDeadline=$true;nativeExecuted=$false;fixtureSha256=(Get-FileHash "$Output/SmokeStub.exe").Hash;summary=$summary.FullName}|ConvertTo-Json -Depth 8|Set-Content "$Output/self-test.json"
Write-Host "Synthetic native runner tests passed: $Output"
