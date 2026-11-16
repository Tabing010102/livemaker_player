param([Parameter(Mandatory)][string]$Request)
$ErrorActionPreference='Stop'
$arguments=Get-Content $Request -Raw|ConvertFrom-Json -AsHashtable
$result=@{passed=$false;error=$null;nativeExecuted=$false}
try{
    & "$PSScriptRoot/Run-Session.ps1" @arguments
    $result.passed=$true
}catch{$result.error=$_.Exception.Message;$result.stack=$_.ScriptStackTrace}
finally{
    $result.nativeExecuted=$arguments.Engine -eq 'Native' -and !$arguments.DryRun
    $result|ConvertTo-Json -Depth 8|Set-Content (Join-Path (Split-Path $Request) 'result.json') -Encoding utf8
}
if(!$result.passed){exit 1}
