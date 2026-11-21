# Shared by the full recorder and focused probes. Logs contain CP932 PChars.
function New-NativeProgress([string]$Work) {
    [Text.Encoding]::RegisterProvider([Text.CodePagesEncodingProvider]::Instance)
    $map=@{}
    $scripts=(Get-Content "$Work/command-map.json" -Raw|ConvertFrom-Json -AsHashtable).scripts
    foreach($page in $scripts.Keys){foreach($row in $scripts[$page]){$key="$page|$($row.line)";if($map.ContainsKey($key)){$map[$key]+=','+$row.type}else{$map[$key]=$row.type}}}
    return @{path="$Work/dbglog.txt";offset=0L;rest=[byte[]]::new(0);map=$map;tail=$null;pages=@{};changed=$false;timeline=[Collections.Generic.List[object]]::new()}
}
function Read-NativeProgress($Progress,[long]$ElapsedMs) {
    $Progress.changed=$false
    if(!(Test-Path $Progress.path)){return}
    $file=[IO.FileStream]::new($Progress.path,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)
    try{
        if($file.Length -le $Progress.offset){return}
        $null=$file.Seek($Progress.offset,[IO.SeekOrigin]::Begin)
        $bytes=[byte[]]::new($file.Length-$Progress.offset);$file.ReadExactly($bytes);$Progress.offset+=$bytes.Length;$Progress.changed=$true
    }finally{$file.Dispose()}
    $buffer=[byte[]]($Progress.rest+$bytes);$end=[Array]::LastIndexOf($buffer,[byte]10)
    if($end -lt 0){$Progress.rest=$buffer;return}
    $Progress.rest=[byte[]]::new($buffer.Length-$end-1);[Array]::Copy($buffer,$end+1,$Progress.rest,0,$Progress.rest.Length)
    foreach($line in [Text.Encoding]::GetEncoding(932).GetString($buffer,0,$end+1) -split "`r?`n"){
        if($line -match '^[0-9A-Fa-f]{8} : (?:<Event>)?(.+)\((\d+)\)$'){
            $page=$Matches[1];$number=[int]$Matches[2]
            if(!$Progress.pages.ContainsKey($page)){$Progress.pages[$page]=$ElapsedMs;$Progress.timeline.Add(@{page=$page;elapsedMs=$ElapsedMs;nativeTickHex=$line.Substring(0,8)})}
            $Progress.tail=@{page=$page;line=$number;type=$Progress.map["$page|$number"];raw=$line}
        }
    }
}
function Save-NativeLogEvidence([string]$Work,[string]$Output) {
    if(Test-Path -LiteralPath $Work){Get-ChildItem -LiteralPath $Work -File -Filter 'probe-dialog-*.txt' | Copy-Item -Destination $Output -Force}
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
function Get-NativeDialogBody($Dialog,[string]$Capture,[string]$Native) {
    if(![string]::IsNullOrWhiteSpace($Dialog.Text)){return @{text=$Dialog.Text;source='static-control'}}
    if($Native -and $Dialog.Class -in 'TMessageForm','TFormError'){
        $painted=Join-Path $Native "probe-dialog-$($Dialog.Handle).txt"
        for($i=0;$i -lt 5;$i++){
            if(Test-Path -LiteralPath $painted){try{$value=[IO.File]::ReadAllText($painted).TrimEnd();if($value){return @{text=$value;source='painted-label'}}}catch [IO.IOException]{}}
            Start-Sleep -Milliseconds 60
        }
    }
    if(!$Capture){return @{text='';source='unavailable'}}
    $path="$Capture.ocr.txt"
    $psi=[Diagnostics.ProcessStartInfo]::new("$env:SystemRoot/System32/WindowsPowerShell/v1.0/powershell.exe");$psi.UseShellExecute=$false;$psi.CreateNoWindow=$true
    foreach($arg in '-NoProfile','-NonInteractive','-ExecutionPolicy','Bypass','-File',"$PSScriptRoot/Read-DialogPixels.ps1",'-Image',$Capture,'-Top',"$($Dialog.BodyTop)",'-Bottom',"$($Dialog.BodyBottom)",'-Output',$path){$psi.ArgumentList.Add($arg)}
    $p=[Diagnostics.Process]::Start($psi)
    try{if(!$p.WaitForExit(5000)){$p.Kill($true);$p.WaitForExit()};if($p.ExitCode -eq 0 -and (Test-Path $path)){$value=[IO.File]::ReadAllText($path);if($value){return @{text=$value;source='screenshot-ocr-ja'}}}}finally{$p.Dispose()}
    return @{text='';source='unavailable'}
}
