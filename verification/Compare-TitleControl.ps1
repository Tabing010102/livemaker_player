# Offline, no game process. Compare the two native wire streams; never consult LMPLAYER_*.
param([Parameter(Mandatory)][string]$Results)
$ErrorActionPreference='Stop'
$pack=$PSScriptRoot;$Results=(Resolve-Path $Results).Path
if(!('LiveMaker.Core.Formats.SaveDat.SaveDatFile' -as [type])){Add-Type -Path "$pack/tools/LiveMaker.Core.dll"}
$manifest=Get-Content "$pack/smoke-manifest.json" -Raw|ConvertFrom-Json -AsHashtable
function Snapshot($id,$path,$number){
    $run=$manifest.runs|Where-Object id -eq $id
    $map=(Get-Content "$pack/$($run.game)/command-map.json" -Raw|ConvertFrom-Json -AsHashtable).scripts
    $opt=[LiveMaker.Core.Formats.SaveDat.SaveReadOptions]@{ParseGames=$false}
    $opt.ResolveCommand=[Func[string,int,LiveMaker.Core.Formats.SaveDat.SaveCommandKind]]{param($page,$pc)
        $type=$map[$page][$pc].type;if($type -in 'Wait','TextIns','Flip','MovieStop'){return $type};return 'None'}
    $f=[LiveMaker.Core.Formats.SaveDat.SaveDatFile]::Read($path,$opt)
    $r=[LiveMaker.Core.Formats.SaveDat.SaveDataCodec]::ReadGame($f.Entries.Where({$_.Name -eq "GAMESAVEDATA$number"})[0].Data,$opt)
    $flat=[ordered]@{}
    function Fields($record,$prefix){foreach($field in $record.Fields){$key="$prefix/$($field.Name)";$v=$field.Value
        switch($field.Storage){
            'Records' {$flat["$key/count"]=$v.Count;for($i=0;$i -lt $v.Count;$i++){
                $n=if($field.Name -in 'Children','NonVisualComponents'){$v[$i].Text('Name')}else{"$i"};Fields $v[$i] "$key/$n"
            }}
            {$_ -in 'SizedRecord','Record'} {Fields $v $key}
            {$_ -in 'FixedBytes','CountedBytes'} {$flat[$key]=[Convert]::ToHexString($v)}
            'String' {$flat[$key]=$v.Text}
            'Extended80' {$flat[$key]=$v.Value}
            'Parser' {$flat[$key]=$v.Render()}
            default {$flat[$key]=$v}
        }
    }}
    Fields $r.Record('Scene') 'Scene';Fields $r.Record('Project') 'Project'
    foreach($v in $r.Records('Variables').Where({$_.Text('Name') -in '選択値','選択実行中','プレビュー選択実行中'})){Fields $v.Record('Value') ('Variables/'+$v.Text('Name'))}
    $flat
}
$wait=$manifest.runs|Where-Object id -eq 'resume-title-wait'
$player=Snapshot $wait.id (Join-Path $pack $wait.seed) 0
$native=Snapshot 'title-native-write' "$Results/title-native-write/saves/save.dat" 54
$differences=@(foreach($key in @($player.Keys)+@($native.Keys)|Sort-Object -Unique){if(!$player.Contains($key) -or !$native.Contains($key) -or $player[$key] -cne $native[$key]){
    [ordered]@{field=$key;player=$player[$key];native=$native[$key]}
}})
$output=Join-Path $Results 'title-control-comparison.json'
@{player=$player;native=$native;differences=$differences}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath $output -Encoding utf8
"$($differences.Count) different fields; title fresh vs cleared, timer callback vs suspended Wait. Full streams: $output"
