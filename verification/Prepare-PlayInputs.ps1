param([Parameter(Mandatory)][string]$Kit,[Parameter(Mandatory)][string]$Repository)
$ErrorActionPreference='Stop'
$Kit=[IO.Path]::GetFullPath($Kit)
$cli="$Kit/bin/LiveMaker.Cli/lmplayer.exe"
$root="$Kit/play-inputs"
New-Item -ItemType Directory -Force "$root/routes","$root/generated" | Out-Null
& "$Repository/build/new-sample-routes.ps1" -OutputDirectory "$root/routes"
Copy-Item "$Repository/build/routes/official-*.json" "$root/routes"
$jobs=@(
    @{name='official-short';route='official-short';game='official-mes-control';until='short-ending-start';slots=@(@{id='official-10';slot=10})},
    @{name='official-long';route='official-long';game='official-mes-control';until='long-ending-start';slots=@(@{id='official-20';slot=20})},
    @{name='official-title';route='official-long';game='official-mes-control';slots=@(@{id='official-23';slot=23})},
    @{name='sample-normal';route='sample-normal';game='sample-context';until='ending-branch';slots=@(@{id='sample-mid';slot=15},@{id='sample-normal';slot=20})},
    @{name='sample-true';route='sample-true';game='sample-context';until='ending-branch';slots=@(@{id='sample-true';slot=20})},
    @{name='sample-corrupt';route='sample-corrupt';game='sample-context';until='ending-unlocked';slots=@(@{id='sample-corrupt';slot=21})},
    @{name='sample-sacrifice';route='sample-sacrifice';game='sample-context';until='ending-unlocked';slots=@(@{id='sample-sacrifice';slot=21})}
)
$inputs=@()
function Invoke-Route([string[]]$Arguments,[string]$Directory){
    $start=[Diagnostics.ProcessStartInfo]::new($cli);$start.UseShellExecute=$false;$start.CreateNoWindow=$true
    $start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
    $start.Environment['DOTNET_BUNDLE_EXTRACT_BASE_DIR']="$Kit/work/bundle"
    foreach($argument in $Arguments){$start.ArgumentList.Add($argument)}
    $process=[Diagnostics.Process]::Start($start);$stdout=$process.StandardOutput.ReadToEndAsync();$stderr=$process.StandardError.ReadToEndAsync()
    try{
        if(!$process.WaitForExit(930000)){$process.Kill($true);$process.WaitForExit();throw "Route watchdog: $Directory"}
        [IO.File]::WriteAllText("$Directory/trace.log",$stdout.GetAwaiter().GetResult());[IO.File]::WriteAllText("$Directory/stderr.log",$stderr.GetAwaiter().GetResult())
        if($process.ExitCode -ne 0){throw "Route failed: $Directory"}
    }finally{if(!$process.HasExited){$process.Kill($true);$process.WaitForExit()};$process.Dispose()}
}
foreach($job in $jobs){
    $directory="$root/generated/$($job.name)"
    New-Item -ItemType Directory -Force $directory | Out-Null
    $game=if($job.game -eq 'sample-context'){"$Kit/sample-context/native/Verify.exe"}else{"$Kit/official-mes-control/loose"}
    $route="$root/routes/$($job.route).json"
    $arguments=@('trace',$game,'--fresh','--route',$route,'--fast','--quiet-pages','--steps','100000000','--time-ms','36000000',
        '--wall-seconds','900','--save-dir',"$directory/saves",'--coverage',"$directory/coverage.json",'--route-report',"$directory/route.json")
    if($job.until){$arguments+=@('--route-until',$job.until)}
    Invoke-Route $arguments $directory
    $coverage=Get-Content "$directory/coverage.json" -Raw | ConvertFrom-Json
    $routeResult=Get-Content "$directory/route.json" -Raw | ConvertFrom-Json
    if(!$routeResult.completed -or $routeResult.failure){throw "Incomplete route: $($job.name)"}
    if($coverage.Errors.Count -or @($coverage.Unimplemented|Where-Object Kind -in 'cmd','func','event').Count){throw "Invalid route diagnostics: $($job.name)"}
    foreach($selection in $job.slots){
        $target="$root/$($selection.id)";New-Item -ItemType Directory -Force $target | Out-Null
        & $cli verify-select-slot "$directory/saves/save.dat" "$target/save.dat" --slot $selection.slot > "$target/selection.json"
        if($LASTEXITCODE -ne 0){throw "Checkpoint selection failed: $($selection.id)"}
        $hashes=Get-Content "$target/selection.json" -Raw | ConvertFrom-Json
        $inputs+=@{id=$selection.id;game=$job.game;route=$job.route;until=$job.until;originalSlot=$selection.slot;uiSlot=0;
            generatedSave="play-inputs/generated/$($job.name)/saves/save.dat";
            save="play-inputs/$($selection.id)/save.dat";inputSha256=$hashes.InputSha256;slotSha256=$hashes.SlotSha256;sha256=$hashes.OutputSha256;
            routeSha256=(Get-FileHash $route).Hash;gameManifestSha256=(Get-FileHash "$Kit/$($job.game)/kit-manifest.json").Hash;
            instructions=$coverage.Instructions;virtualTimeMs=$coverage.VirtualTimeMs;resourceDiagnostics=@($coverage.Unimplemented|Where-Object Kind -eq 'resource')}
    }
    if($job.name -in 'sample-normal','sample-true'){
        $continuation="$directory/baseline";New-Item -ItemType Directory -Force "$continuation/saves" | Out-Null
        Copy-Item "$directory/saves/save.dat" "$continuation/saves/save.dat"
        Invoke-Route @('trace',$game,'--route',$route,'--load-slot','20','--route-after','ending-branch','--route-until','ending-unlocked','--fast','--quiet-pages',
            '--steps','1000000','--time-ms','900000','--wall-seconds','120','--save-dir',"$continuation/saves",'--coverage',"$continuation/coverage.json") $continuation
        & $cli verify-select-slot "$continuation/saves/save.dat" "$root/$($job.name)/baseline/save.dat" --slot 21 > "$root/$($job.name)/baseline-selection.json"
        if($LASTEXITCODE -ne 0){throw 'Could not prepare the Player ending baseline.'}
        $baselineHashes=Get-Content "$root/$($job.name)/baseline-selection.json" -Raw | ConvertFrom-Json
        ($inputs | Where-Object id -eq $job.name).baseline=@{originalSlot=21;save="play-inputs/$($job.name)/baseline/save.dat";
            generatedSave="play-inputs/generated/$($job.name)/baseline/saves/save.dat";inputSha256=$baselineHashes.InputSha256;
            slotSha256=$baselineHashes.SlotSha256;sha256=$baselineHashes.OutputSha256}
    }
}
$inputs | ConvertTo-Json -Depth 20 | Set-Content "$root/inputs.json" -Encoding utf8

# Reuse the existing map/save-flow session for the middle-chapter reverse interoperability check.
$baseSteps=@(Get-Content "$Kit/scripts/guide-steps.json" -Raw | ConvertFrom-Json -AsHashtable)
$mapStep=$baseSteps | Where-Object id -eq 'sample-save'
$mapStep.minutes=8;$mapStep.references+=@('PLAY-M1')
$mapStep.instructions=$mapStep.instructions.Replace('新游戏到首个地图','先通过LOAD读取第一格的中章地图（来自正常路线slot15，无缩略图也可加载）')
foreach($index in 0,1){$mapStep.runs[$index].import='#play-inputs/sample-mid/save.dat';$mapStep.runs[$index].dryScenario='play-sample-map.json'}
$mapStep.runs[2].dryScenario='play-return-eighth.json'
$mapStep.runs[3].import='native/saves/save.dat';$mapStep.runs[3].dryScenario='play-return-eighth.json'
$mapStep.runs+=@{name='player-return';engine='Player';game='sample-context';seconds=60;automated=$true;import='native/saves/save.dat';scenario='play-return-eighth.json';dryScenario='play-return-eighth.json';instructions='最后由隐藏播放器自动读回原版新存的第8格，截图并重存。'}
$mapStep.compare=@(@{reference='native';player='player-return';slot=7;allVariables=$true;game='sample-context'})
$baseSteps | ConvertTo-Json -Depth 35 | Set-Content "$Kit/scripts/guide-steps.json" -Encoding utf8

# Dedicated savedata exports use complete game variables, including persistent status, rather than synthetic vk_ probes.
$steps=@()
foreach($case in @(
    @{id='play-official-10';input='official-10';game='official-mes-control';title='官方短结局：原版重存再读回';minutes=3},
    @{id='play-official-20';input='official-20';game='official-mes-control';title='官方长结局与片尾';minutes=3},
    @{id='play-official-23';input='official-23';game='official-mes-control';title='官方标题检查点与永久解锁';minutes=2},
    @{id='play-normal';input='sample-normal';game='sample-context';title='样例普通结局与重启解锁';minutes=3},
    @{id='play-true';input='sample-true';game='sample-context';title='样例真结局对照';minutes=4;optional=$true},
    @{id='play-corrupt';input='sample-corrupt';game='sample-context';title='样例堕落结局对照';minutes=4;optional=$true},
    @{id='play-sacrifice';input='sample-sacrifice';game='sample-context';title='样例生贄结局对照';minutes=4;optional=$true}
)){
    $official=$case.game -eq 'official-mes-control'
    $text='标题选择続きから（LOAD），加载第一格。有标题但没有缩略图是正常的：这格来自路线检查点。'
    if($case.input -eq 'official-23'){$text+='加载后应回标题；记下BGM是否静音。点「はじめから」，松开Ctrl，不开快进，逐页点击；观察成夫、其田台词是否在框内分页、有NEXT、能继续到可保存页。'}
    if($official){$text+='在下一可保存页通过SAVE存到第二格。官方界面没有备注栏，直接保存即可。'}
    elseif($case.input -eq 'sample-sacrifice'){$text+='片尾直接进周回菜单，没有普通可保存页；可选「セーブする」存到第二格。若不能存，可跳过重存，在答卷注明。'}
    else{$text+='在下一可保存页通过SAVE存到第二格（备注VERIFY），继续剧情。若该位置不允许保存，请在答卷记录具体位置。'}
    if($case.input -eq 'official-23'){$text+='再回标题正常关闭。'}
    else{
        $text+='推进到片尾（可按Ctrl加速）；片尾停住时按Enter。回标题后检查CG/回想，再关闭；随后重开再检查解锁仍在。'
        if($case.input -eq 'sample-normal'){$text+='最后分支请选择「答えられない」，结尾选「周回しないでタイトルに戻る」再「タイトルに戻る」。'}
        if($case.input -eq 'sample-true'){$text+='最后分支请选择「自分がデメアになる」，结尾不要周回，返回标题。'}
        if($case.input -in 'sample-corrupt','sample-sacrifice'){$text+='此检查点已通过正常战斗解锁，只测最后片段与解锁保持，不将它声称为从零产生解锁。'}
        if(!$official){$text+='回想进入【ストーリー/NPC】，向下翻两页寻找对应结局条目。'}
    }
    $runs=@(@{name='native';engine='Native';game=$case.game;seconds=180;import="#play-inputs/$($case.input)/save.dat";dryScenario='play-load-first.json'})
    $runs+=@{name='player-return';engine='Player';game=$case.game;seconds=60;automated=$true;import='native/saves/save.dat';scenario='play-return-second.json';dryScenario='play-return-second.json';instructions='隐藏播放器自动读回原版第二格，推进一页并截图重存。'}
    $runs+=@{name='restart-native';engine='Native';game=$case.game;seconds=45;import='native/saves/save.dat';dryScenario='play-title-check.json';instructions='重启后只检查标题、第二周目及CG/回想解锁，再关闭。'}
    $compare=@(@{reference='native';player='player-return';slot=1;allVariables=$true;game=$case.game})
    $compare+=@{reference='native';player='restart-native';slot=0;allVariables=$true;game=$case.game}
    $baseline=if($case.input -in 'sample-normal','sample-true'){"#play-inputs/$($case.input)/baseline/save.dat"}else{"#play-inputs/$($case.input)/save.dat"}
    $scenarioName=switch($case.input){'official-10'{'official-ending-short'};'official-20'{'official-ending-long'};'official-23'{'play-official-title'};default{"sample-ending-$($case.input.Substring(7))"}}
    $scenarioPath=if($case.input -eq 'official-23'){"$Repository/verification/scenarios/$scenarioName.json"}else{"$Repository/build/scenarios/$scenarioName.json"}
    $scenario=Get-Content $scenarioPath -Raw | ConvertFrom-Json -AsHashtable
    foreach($action in $scenario.steps){if($action.action -eq 'load'){$action.slot=0}}
    [void]$scenario.Remove('restarts');$scenario.timeoutMs=900000
    $scenario | ConvertTo-Json -Depth 35 | Set-Content "$Kit/scripts/scenarios/baseline-$($case.input).json" -Encoding utf8
    $runs+=@{name='player-baseline';engine='Player';game=$case.game;seconds=900;automated=$true;import=$baseline;scenario="baseline-$($case.input).json";dryScenario="baseline-$($case.input).json";instructions='隐藏播放器基线自动快进并截图，无需操作；按结局页/片尾/标题/回想命名，供协调者按同一逻辑页配对。'}
    $compare+=@{reference='native';player='player-baseline';slot=0;allVariables=$true;game=$case.game}
    $steps+=@{id=$case.id;title=$case.title;minutes=$case.minutes;optional=[bool]$case.optional;references=@('PLAY-M1','PLAY-M2');instructions=$text;runs=$runs;compare=$compare;
        logicalPages=@($scenario.steps | Where-Object action -eq 'capture' | ForEach-Object {$_.name});
        questions=@('原版能否加载、在第二格重存并继续剧情/操作下一菜单？','片尾、标题、CG/回想及重启后的解锁是否正常？请备注未能观察的部分。')}
}
$steps | ConvertTo-Json -Depth 30 | Set-Content "$root/guide-play.json" -Encoding utf8
