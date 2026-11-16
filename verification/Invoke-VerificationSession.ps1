# A fresh Job owns each worker and every descendant, including LEProc and decoder tools.
param([Parameter(Mandatory)][hashtable]$Arguments)
$ErrorActionPreference='Stop'
foreach($key in @($Arguments.Keys)){if($Arguments[$key] -is [Management.Automation.SwitchParameter]){$Arguments[$key]=[bool]$Arguments[$key]}}
if(!('NativeSmokeJob' -as [type])){Add-Type -Path "$PSScriptRoot/NativeCapture.cs","$PSScriptRoot/NativeSmokeHost.cs"}
$requestRoot=Join-Path $Arguments.Kit ('work/session-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $requestRoot|Out-Null
$Arguments|ConvertTo-Json -Depth 30|Set-Content "$requestRoot/request.json" -Encoding utf8
$job=[NativeSmokeJob]::new();$process=$null
$deadline=if($Arguments.WallTimeoutSeconds){[int]$Arguments.WallTimeoutSeconds+8}elseif($Arguments.Automated){250}else{[int]$Arguments.Seconds+25}
try{
    $process=$job.Launch((Get-Command pwsh -CommandType Application).Source,('-NoProfile -File "'+$PSScriptRoot+'/Session-Worker.ps1" -Request "'+$requestRoot+'/request.json"'),$Arguments.Kit)
    if(!$process.WaitForExit($deadline*1000)){throw "Session Job deadline (${deadline}s)"}
    $resultPath="$requestRoot/result.json"
    if(!(Test-Path $resultPath)){throw "Session worker exited without a result (exit=$($process.ExitCode))"}
    $result=Get-Content $resultPath -Raw|ConvertFrom-Json
    if(Test-Path $Arguments.Output){Copy-Item $resultPath (Join-Path $Arguments.Output 'worker.json')}
    if($process.ExitCode -ne 0 -or !$result.passed){throw $result.error}
}finally{
    $job.Dispose()
    if($process){$process.WaitForExit(3000)|Out-Null;$process.Dispose()}
}
