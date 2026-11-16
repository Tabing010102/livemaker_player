#requires -Version 7.0
param(
    [string]$Kit=(Split-Path $PSScriptRoot), [string]$Output,
    [switch]$DryRun, [switch]$RecordAudio,
    [ValidateRange(5,3600)][int]$GlobalSeconds=900, [string[]]$Only=@(), [string[]]$Redo=@()
)
$ErrorActionPreference='Stop'
$Kit=[IO.Path]::GetFullPath($Kit)
if(!$Output){$Output=Join-Path $Kit $(if($DryRun){'results-coordinator-dryrun'}else{'results'})}
$Output=[IO.Path]::GetFullPath($Output);New-Item -ItemType Directory -Force $Output|Out-Null
Add-Type -Path "$PSScriptRoot/NativeCapture.cs","$PSScriptRoot/NativeSmokeHost.cs"
$job=[NativeSmokeJob]::new();$process=$null;$clock=[Diagnostics.Stopwatch]::StartNew()
$result=@{schema=1;source='coordinator';dryRun=[bool]$DryRun;globalSeconds=$GlobalSeconds;timeout=$false;exitCode=$null}
try{
    $arguments='-NoProfile -File "'+$PSScriptRoot+'/Start-Verification.ps1" -Coordinator -Kit "'+$Kit+'" -Output "'+$Output+'" -GlobalSeconds '+$GlobalSeconds
    if($DryRun){$arguments+=' -DryRun'};if($RecordAudio){$arguments+=' -CoordinatorRecordAudio'}
    if($Only.Count){$arguments+=' -Only "'+($Only -join ',')+'"'};if($Redo.Count){$arguments+=' -Redo "'+($Redo -join ',')+'"'}
    $process=$job.Launch((Get-Command pwsh -CommandType Application).Source,$arguments,$Kit)
    if(!$process.WaitForExit($GlobalSeconds*1000)){$result.timeout=$true;throw 'Coordinator global Job deadline'}
    $result.exitCode=$process.ExitCode
    if($process.ExitCode){throw "Coordinator exited with code $($process.ExitCode); inspect progress.json"}
}finally{
    $job.Dispose();if($process){$process.WaitForExit(3000)|Out-Null;$process.Dispose()}
    $result.wallMs=$clock.ElapsedMilliseconds;$result|ConvertTo-Json|Set-Content "$Output/coordinator-host.json" -Encoding utf8
}
