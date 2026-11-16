# Integration exercise: actual hidden Player DryRun, closed stdin, shared progress and failed-step skip.
#requires -Version 7.0
param([Parameter(Mandatory)][string]$Kit,[Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
$Kit=[IO.Path]::GetFullPath($Kit);$Output=[IO.Path]::GetFullPath($Output)
if((Test-Path $Output) -and (Get-ChildItem $Output -Force)){throw 'Fresh coordinator test output required'}
New-Item -ItemType Directory -Force $Output|Out-Null
function Invoke-Closed([string]$Script,[string[]]$Arguments,[string]$Log,[int]$Seconds){
    $start=[Diagnostics.ProcessStartInfo]::new('pwsh');$start.UseShellExecute=$false;$start.RedirectStandardInput=$true;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
    $start.StandardOutputEncoding=[Text.Encoding]::UTF8;$start.StandardErrorEncoding=[Text.Encoding]::UTF8
    foreach($arg in @('-NoProfile','-File',$Script)+$Arguments){$start.ArgumentList.Add($arg)}
    $process=[Diagnostics.Process]::Start($start);$process.StandardInput.Close();$stdout=$process.StandardOutput.ReadToEndAsync();$stderr=$process.StandardError.ReadToEndAsync()
    try{
        if(!$process.WaitForExit($Seconds*1000)){$process.Kill($true);$process.WaitForExit();throw 'Coordinator integration host timeout'}
        [IO.File]::WriteAllText($Log,$stdout.GetAwaiter().GetResult()+$stderr.GetAwaiter().GetResult())
        if($process.ExitCode){throw "Coordinator integration exited $($process.ExitCode): $Log"}
    }finally{$process.Dispose()}
}
$zips=@(Get-ChildItem $Kit -File -Filter *.zip|Select-Object -ExpandProperty FullName)
Invoke-Closed "$Kit/scripts/Start-Coordinator.ps1" @('-Kit',$Kit,'-Output',"$Output/shared",'-DryRun','-GlobalSeconds','900') "$Output/coordinator.log" 930
if(@(Get-ChildItem $Kit -File -Filter *.zip|Where-Object {$_.FullName -notin $zips}).Count){throw 'Coordinator produced a user-looking zip'}
$state=Get-Content "$Output/shared/progress.json" -Raw|ConvertFrom-Json -AsHashtable
$ids=@((Get-Content "$Kit/scripts/coordinator-plan.json" -Raw|ConvertFrom-Json).steps.id)
if($state.steps.Count -ne $ids.Count -or $state.devicesAnswered -or $state.ContainsKey('audioAvailable') -or $state.ContainsKey('nonDefaultMidi') -or $state.ContainsKey('recordAudio')){throw 'Coordinator answered user device questions or missed steps'}
foreach($id in $ids){
    $record=$state.steps[$id]
    if($record.source -ne 'coordinator' -or $record.status -notin 'completed','failed' -or !$record.answers.Count){throw "Invalid coordinator progress: $id"}
    foreach($answer in $record.answers){if($answer.source -ne 'coordinator' -or $answer.answer -ne '协调者无人值守，见证据'){throw 'Coordinator answer was confused with a user answer'}}
    if($record.status -ne 'completed'){throw "Hidden Player preflight failed: $id; inspect its run/comparison evidence"}
    foreach($run in $record.runs){
        $directory=Join-Path "$Output/shared/$($record.directory)" $run.path
        if($run.status -ne 'completed' -or !(Test-Path "$directory/host.json") -or !(Test-Path "$directory/player-report.json")){throw "Worker did not execute the hidden Player: $id/$($run.name)"}
        $hostInfo=Get-Content "$directory/host.json" -Raw|ConvertFrom-Json
        if(!$hostInfo.dryRun -or $hostInfo.actualEngine -ne 'Player' -or $hostInfo.failure){throw 'Preflight exercise used the wrong engine or failed'}
    }
}
# A completed and a simulated failed coordinator step must both be skipped by the user entry.
$observedStatuses=@($state.steps.GetEnumerator()|ForEach-Object {@{id=$_.Key;status=$_.Value.status}})
$state.steps['menu-layout'].status='failed';$state.steps['menu-layout'].error='Synthetic failed preflight for skip verification'
$before=@{};foreach($id in $ids){$before[$id]=$state.steps[$id].directory}
$state|ConvertTo-Json -Depth 40|Set-Content "$Output/shared/progress.json" -Encoding utf8
Invoke-Closed "$Kit/scripts/Start-Verification.ps1" @('-Kit',$Kit,'-Output',"$Output/shared",'-DryRun','-Only',($ids -join ',')) "$Output/user-resume.log" 60
$after=Get-Content "$Output/shared/progress.json" -Raw|ConvertFrom-Json -AsHashtable
foreach($id in $ids){if($after.steps[$id].directory -ne $before[$id] -or $after.steps[$id].source -ne 'coordinator'){throw "User reran coordinator step: $id"}}
if($after.steps['menu-layout'].status -ne 'failed'){throw 'Failed preflight was hidden as completed'}
if(!('NativeSmokeHost' -as [type])){Add-Type -Path "$PSScriptRoot/NativeCapture.cs","$PSScriptRoot/NativeSmokeHost.cs"}
foreach($root in "$Kit/work","$Kit/bin"){
    $owned=[NativeSmokeHost]::ProcessesUnder($root)
    try{if($owned.Count){throw 'Residual kit processes after coordinator exercise'}}finally{foreach($p in $owned){$p.Dispose()}}
}
@{passed=$true;nativeExecuted=$false;closedStdin=$true;deviceQuestionsUntouched=$true;coordinatorProducedNoZip=$true;failedAndCompletedSkipped=$true;
    stepCount=$ids.Count;results="$Output/shared/progress.json";observedStatuses=$observedStatuses}|
    ConvertTo-Json -Depth 10|Set-Content "$Output/self-test.json" -Encoding utf8
Write-Host "Coordinator integration passed: $Output"
