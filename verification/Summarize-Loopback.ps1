param([Parameter(Mandatory)][string]$Directory)
$ErrorActionPreference='Stop'
$path=Join-Path $Directory 'loopback.json'
if(!(Test-Path $path)){return}
$audio=Get-Content $path -Raw|ConvertFrom-Json
$hostInfo=Get-Content (Join-Path $Directory 'host.json') -Raw|ConvertFrom-Json
$segments=@()
if($audio.LevelMetricsAvailable -and $audio.Seconds.Count){
    $offset=([datetime]$audio.StartedUtc-[datetime]$hostInfo.startedUtc).TotalSeconds
    $timelinePath=Join-Path $Directory 'native-timeline.json'
    $timeline=if(Test-Path $timelinePath){@(Get-Content $timelinePath -Raw|ConvertFrom-Json|Where-Object {$_.page -notmatch '(tick|feedback|snapshot)\.lsb$'})}else{@()}
    if(!$timeline.Count){$timeline=@(@{page='whole-run';elapsedMs=0})}
    for($i=0;$i -lt $timeline.Count;$i++){
        $start=[math]::Max(0,$timeline[$i].elapsedMs/1000-$offset)
        $end=if($i+1 -lt $timeline.Count){$timeline[$i+1].elapsedMs/1000-$offset}else{$audio.Frames/$audio.SampleRate}
        $bins=@($audio.Seconds|Where-Object {$_.StartSeconds -ge $start -and $_.StartSeconds -lt $end})
        if(!$bins.Count){continue}
        $squares=0.0;$frames=0L;$peak=0.0
        foreach($bin in $bins){$squares+=$bin.Rms*$bin.Rms*$bin.Frames;$frames+=$bin.Frames;$peak=[math]::Max($peak,$bin.Peak)}
        $rms=[math]::Sqrt($squares/[math]::Max(1,$frames))
        $segments+=@{page=$timeline[$i].page;startSeconds=$start;endSeconds=$end;measuredSeconds=$frames/$audio.SampleRate;peak=$peak;rms=$rms;
            rmsDbFS=$(if($rms -gt 0){20*[math]::Log10($rms)}else{$null});signalAboveMinus60Db=($rms -gt 0.001)}
    }
}
@{schema=1;systemWide=$true;levelMetricsAvailable=[bool]$audio.LevelMetricsAvailable;error=$audio.Error;segments=$segments;
    note='One-second bins aligned to first-seen LiveLog pages. Signal presence is objective evidence, not a device/listening answer or proof of correct tail samples; other applications can contribute.'}|
    ConvertTo-Json -Depth 10|Set-Content (Join-Path $Directory 'audio-segments.json') -Encoding utf8
