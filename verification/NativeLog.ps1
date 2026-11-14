# Shared by the full recorder and focused probes. Logs contain CP932 PChars.
function Save-NativeLogEvidence([string]$Work,[string]$Output) {
    foreach($name in 'dbglog.txt','probe-livelog.txt','probe-process.json','command-map.json') {
        $path=Join-Path $Work $name
        if(Test-Path -LiteralPath $path){Copy-Item -LiteralPath $path -Destination (Join-Path $Output $name) -Force}
    }
    $path=Join-Path $Output 'probe-livelog.txt'
    if(!(Test-Path $path)){$path=Join-Path $Output 'dbglog.txt'}
    if(!(Test-Path $path)){return}
    [Text.Encoding]::RegisterProvider([Text.CodePagesEncodingProvider]::Instance)
    $lines=[IO.File]::ReadAllLines($path,[Text.Encoding]::GetEncoding(932))
    $commands=@($lines|Where-Object {$_ -match '^[0-9a-fA-F]{8} : '});$last=$commands|Select-Object -Last 1
    $result=[ordered]@{schema=1;commandLines=$commands.Count;lastRaw=$last;finalSeen=($lines -contains '# LiveLogFinal');
        note='Logged before execution; the tail is a suspect command, not proof of success. A suspended Wait is not repeated.'}
    if($last -match '^[0-9a-fA-F]{8} : (?:<Event>)?(.+)\((\d+)\)$') {
        $page=$Matches[1].Replace('/','\');$line=[int]$Matches[2];$result.page=$page;$result.line=$line
        $mapPath=Join-Path $Output 'command-map.json'
        if(Test-Path $mapPath){
            $map=Get-Content $mapPath -Raw|ConvertFrom-Json -AsHashtable
            $key=@($map.scripts.Keys)|Where-Object {$_.Replace('/','\') -eq $page}|Select-Object -First 1
            $result.commands=@(if($key){$map.scripts[$key]|Where-Object {[int]$_.line -eq $line}})
        }
    }
    $result|ConvertTo-Json -Depth 8|Set-Content (Join-Path $Output 'last-command.json') -Encoding utf8
}
