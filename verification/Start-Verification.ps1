#requires -Version 7.0
param(
    [string]$Kit = (Split-Path $PSScriptRoot), [string]$Output,
    [switch]$DryRun, [switch]$IncludeOptional, [string[]]$Only = @(), [string[]]$Redo = @(),
    [switch]$Coordinator, [switch]$CoordinatorRecordAudio,
    [ValidateRange(5,3600)][int]$GlobalSeconds=900
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$Kit=[IO.Path]::GetFullPath($Kit)
$Only=@($Only|ForEach-Object {$_.Split(',')}|Where-Object {$_});$Redo=@($Redo|ForEach-Object {$_.Split(',')}|Where-Object {$_})
$clock=[Diagnostics.Stopwatch]::StartNew()
if (!$Output) { $Output=Join-Path $Kit $(if ($DryRun) { 'results-dryrun' } else { 'results' }) }
$Output=[IO.Path]::GetFullPath($Output)
New-Item -ItemType Directory -Force $Output,"$Kit/work" | Out-Null
$lock=$null;$kitLock=$null
try { $lock=[IO.File]::Open("$Output/session.lock",[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None) }
catch { throw '同一结果目录已有验证引导运行，请只保留一个窗口。' }
$statePath="$Output/progress.json"; $wallPath="$Kit/work/wallpaper-recovery.json"
function Write-Json($Path,$Value) { $Value | ConvertTo-Json -Depth 40 | Set-Content "$Path.new" -Encoding utf8; Move-Item "$Path.new" $Path -Force }
function Save-State { Write-Json $statePath $script:state }
function Ask($Message,$Default='1') {
    if($Coordinator){throw 'Coordinator path attempted an interactive prompt'}
    if ($DryRun) { Write-Host "[演练自动回答 $Default] $Message"; return $Default }
    return (Read-Host $Message)
}
function Restore-Wallpaper {
    if (!(Test-Path $wallPath)) { return }
    [VerificationWallpaper]::RestoreJson([IO.File]::ReadAllText($wallPath))
    Remove-Item $wallPath
    Write-Host '原桌面壁纸已恢复。'
}
function Resolve-Evidence([string]$Path,[string]$Current) {
    if ($Path.StartsWith('#')) { return Join-Path $Kit $Path.Substring(1) }
    if ($Path.StartsWith('@')) {
        $parts=$Path.Substring(1).Split('/',2)
        $prior=$script:state.steps[$parts[0]]
        if (!$prior -or !$prior.directory) { throw "依赖步骤尚无结果：$($parts[0])" }
        return Join-Path (Join-Path $Output $prior.directory) $parts[1]
    }
    return Join-Path $Current $Path
}
function Export-Feedback {
    $files=@(Get-ChildItem $Output -Recurse -File | Where-Object {
        $_.Name -notin 'session.lock','artifact-inventory.json' -and $_.Extension -in '.json','.jsonl','.log','.txt','.md','.png','.gal','.dat','.wav','.mp4' -and
        [IO.Path]::GetRelativePath($Output,$_.FullName).Replace('\','/') -notmatch '(^|/)(cache|bundle|work)(/|$)'
    })
    $inventory=@($files | ForEach-Object {
        @{path=[IO.Path]::GetRelativePath($Output,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash $_.FullName).Hash}
    })
    Write-Json "$Output/artifact-inventory.json" $inventory
    if($Coordinator){Write-Host "协调者证据保存在 $Output；用户入口将跳过已预跑步骤（含失败）。";return}
    $zip="$Kit/验证结果-$(if($DryRun){'演练-'}else{''})$([DateTime]::Now.ToString('yyyyMMdd-HHmmss')).zip"
    $stream=[IO.File]::Create($zip); $archive=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in @($files) + @(Get-Item "$Output/artifact-inventory.json")) {
            # Game assets, binary bundles and cache directories are never feedback artifacts.
            $relative=[IO.Path]::GetRelativePath($Output,$file.FullName).Replace('\','/')
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$file.FullName,$relative,[IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    } finally { $archive.Dispose(); $stream.Dispose() }
    Write-Host "`n请把这个文件发回：$zip" -ForegroundColor Green
    Write-Host '中断也可发送当前zip；再次双击开始验证会接着做。'
    return $zip
}
try {
    $kitLock=[IO.File]::Open("$Kit/work/kit-session.lock",'OpenOrCreate','ReadWrite','None')
    if(!('NativeSmokeJob' -as [type])){Add-Type -Path "$PSScriptRoot/NativeCapture.cs","$PSScriptRoot/NativeSmokeHost.cs"}
    foreach($root in "$Kit/work","$Kit/bin"){
        foreach($p in [NativeSmokeHost]::ProcessesUnder($root)){try{if(!$p.HasExited){$p.Kill($true);$p.WaitForExit(3000)|Out-Null}}finally{$p.Dispose()}}
    }
    if (!("VerificationHostProbe" -as [type])) { Add-Type -Path "$PSScriptRoot/HostProbe.cs" }
    if (!("VerificationWallpaper" -as [type])) { Add-Type -Path "$PSScriptRoot/WallpaperRecovery.cs" }
    Restore-Wallpaper
    $hash=(Get-FileHash "$Kit/kit-manifest.json").Hash
    $buildHash=if(Test-Path "$Kit/build-info.json"){(Get-FileHash "$Kit/build-info.json").Hash}else{''}
    if (Test-Path $statePath) {
        $script:state=Get-Content $statePath -Raw | ConvertFrom-Json -AsHashtable
        if ($state.kitSha256 -ne $hash -or $state.buildInfoSha256 -ne $buildHash -or $state.dryRun -ne [bool]$DryRun) { throw '套件版本/演练标记与既有进度不同，请使用新的结果目录。' }
    } else {
        $script:state=@{schema=2;kitSha256=$hash;buildInfoSha256=$buildHash;dryRun=[bool]$DryRun;startedUtc=[DateTime]::UtcNow.ToString('O');steps=@{};reboot=$null}
    }
    $steps=@(Get-Content "$PSScriptRoot/guide-steps.json" -Raw | ConvertFrom-Json -AsHashtable)
    if (Test-Path "$Kit/guide-extra.json") { $steps+=@(Get-Content "$Kit/guide-extra.json" -Raw | ConvertFrom-Json -AsHashtable) }
    $steps=@($steps|Where-Object {!$_.deferred})
    $steps=@($steps | Where-Object { !$_.optional }) + @($steps | Where-Object { $_.optional })
    $coordinatorPlan=Get-Content "$PSScriptRoot/coordinator-plan.json" -Raw|ConvertFrom-Json -AsHashtable
    $preflight=@{};foreach($entry in $coordinatorPlan.steps){$preflight[$entry.id]=$entry}
    foreach($step in $steps|Where-Object {$preflight.ContainsKey($_.id)}){
        $spec=$preflight[$step.id]
        if(@($step.runs|Where-Object {!$spec.runs.ContainsKey($_.name)}).Count -or $spec.runs.Count -ne $step.runs.Count){throw "Incomplete coordinator plan: $($step.id)"}
    }
    if (@($steps.id | Group-Object | Where-Object Count -gt 1).Count) { throw 'Duplicate guide step id.' }
    Copy-Item "$Kit/kit-manifest.json" $Output -Force
    Write-Json "$Output/guide-steps.json" $steps
    if (Test-Path "$Kit/build-info.json") { Copy-Item "$Kit/build-info.json" $Output -Force }
    if (Test-Path "$Kit/play-inputs/inputs.json") { Copy-Item "$Kit/play-inputs/inputs.json" "$Output/play-inputs.json" -Force }
    foreach ($id in $Redo) { if($Coordinator -or $state.steps[$id].source -ne 'coordinator'){[void]$state.steps.Remove($id)} }
    foreach($old in $state.steps.Values){if($old.source -eq 'coordinator' -and $old.status -eq 'running'){$old.status='failed';$old.error='Coordinator interrupted before completion';$old.endedUtc=[DateTime]::UtcNow.ToString('O')}}
    $drive=[IO.DriveInfo]::new([IO.Path]::GetPathRoot($Kit))
    $osInfo=Get-CimInstance Win32_OperatingSystem -Property LastBootUpTime,TotalVisibleMemorySize
    $devices=@{timestampUtc=[DateTime]::UtcNow.ToString('O');os=[Environment]::OSVersion.VersionString;pwsh=$PSVersionTable.PSVersion.ToString();
        freeBytes=$drive.AvailableFreeSpace;physicalMemoryBytes=([long]$osInfo.TotalVisibleMemorySize*1024);displays=@([VerificationHostProbe]::Displays());audio=@([VerificationHostProbe]::Audio());midi=@([VerificationHostProbe]::Midi());
        localeEmulatorPresent=(Test-Path 'C:\Program Files (x86)\Locale.Emulator\LEProc.exe');midiMapperNote='Index -1 is MIDI_MAPPER; device names are an inventory, not proof of which physical device produced sound.'}
    Write-Json "$Output/devices-$([DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')).json" $devices
    foreach ($exe in 'LiveMaker.Player/LiveMaker.Player.exe','LiveMaker.Cli/lmplayer.exe') { if (!(Test-Path "$Kit/bin/$exe")) { throw "套件缺少程序：$exe" } }
    if (!$DryRun -and !$devices.localeEmulatorPresent) { throw '未找到 Locale Emulator，请联系协调者补齐后继续。' }
    if ($drive.AvailableFreeSpace -lt 4GB) { throw '套件所在磁盘需要至少4GB剩余空间。' }
    if(!$Coordinator){
        Write-Host "显示器 $($devices.displays.Count) 台；音频输出 $($devices.audio.Count) 项；MIDI输出 $($devices.midi.Count) 项。"
        $devices.midi | Format-Table Index,Name,Technology | Out-Host
        Write-Host '协调者预跑步骤（completed或failed均不向用户重复）：'
        foreach($entry in $coordinatorPlan.steps){Write-Host "  $($entry.id): $(if($state.steps[$entry.id]){$state.steps[$entry.id].status}else{'尚未预跑，交给协调者'})"}
        Write-Host '留给你的步骤与预计分钟（可选项可跳过；必做约1小时）：'
        foreach($step in $steps|Where-Object {!$preflight.ContainsKey($_.id)}){Write-Host "  $($step.title): $($step.minutes)分钟$(if($step.optional){'（可选）'})"}
    }
    if (!$Coordinator -and !$state.devicesAnswered) {
        $state.audioAvailable=Ask '扬声器/耳机能正常发声吗？1 是 / 2 否' '1'
        $state.nonDefaultMidi=Ask '你是否安装/使用非默认MIDI音源或映射器？1 没有 / 2 有 / 3 不知道' '3'
        $state.recordAudio='2'
        if (!$DryRun -and $devices.audio.Count -gt 0 -and $state.audioAvailable -ne '2') {
            $recordChoice=Ask 'media/MIDI 步骤将录下默认输出设备的全部系统声音，请关闭其它发声程序。回车或1同意录音 / 2只填写听感' '1'
            $state.recordAudio=if ([string]::IsNullOrWhiteSpace($recordChoice) -or $recordChoice -eq '1') {'1'} else {'2'}
        }
        $state.devicesAnswered=$true; Save-State
    }
    $boot=$osInfo.LastBootUpTime.ToUniversalTime().ToString('O')
    # A pending cold-start is always first after resume, before any Player process warms resources.
    if (!$Coordinator -and $state.reboot) {
        if (!$DryRun -and $state.reboot.boot -eq $boot) { Write-Host '冷启动已准备；请自行重启电脑后再双击开始。'; return }
        $steps=@($steps | Where-Object id -eq 'cold-start') + @($steps | Where-Object id -ne 'cold-start')
    }
    foreach ($step in $steps) {
        $id=$step.id
        if($Coordinator -and !$preflight.ContainsKey($id)){continue}
        if(!$Coordinator -and !$DryRun -and $preflight.ContainsKey($id)){continue}
        if ($Only.Count -and $id -notin $Only -and !($id -eq 'cold-start' -and $state.reboot)) { continue }
        if(!$Coordinator -and $state.steps[$id].source -eq 'coordinator' -and $state.steps[$id].status -in 'completed','failed'){continue}
        if ($state.steps[$id].status -in 'completed','skipped') { continue }
        if ($step.condition -eq 'nonDefaultMidi' -and $state.nonDefaultMidi -eq '1') { $state.steps[$id]=@{status='skipped';reason='用户未使用非默认MIDI设备';endedUtc=[DateTime]::UtcNow.ToString('O')}; Save-State; continue }
        if ($DryRun -and $step.optional -and !$IncludeOptional) { $state.steps[$id]=@{status='skipped';reason='Optional dry-run step';endedUtc=[DateTime]::UtcNow.ToString('O')}; Save-State; continue }
        if(!$Coordinator){Write-Host "`n【$($step.title)】约$($step.minutes)分钟$(if($step.optional){'（可选）'})" -ForegroundColor Cyan;Write-Host $step.instructions}
        if(!$Coordinator -and !$DryRun -and $id -eq 'media'){Write-Host $(if($state.recordAudio -eq '1'){'本步已启用默认输出回环录音。'}else{'本步未启用录音，请记录各段听感和设备状态。'})}
        $choice=if($Coordinator){''}else{Ask '回车开始 / S跳过 / Q打包并稍后继续' ''}
        if ($choice -eq 'q') { break }
        if ($choice -eq 's') { $state.steps[$id]=@{status='skipped';reason=(Ask '跳过原因（可空）' 'dry-run');endedUtc=[DateTime]::UtcNow.ToString('O')}; Save-State; continue }
        if ($step.kind -eq 'reboot' -and !$state.reboot -and !$DryRun) {
            Write-Host '先用20秒准备相同的字体/发布包缓存；随后退出，等待你自行重启。'
            $warmup="preboot-$([DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss'))"
            & "$PSScriptRoot/Run-Session.ps1" -Kit $Kit -Game "$Kit/sample-context" -Output "$Output/$warmup" -Engine Player -Seconds 20 -FontCache "$Kit/work/cold-font-cache"
            $state.reboot=@{boot=$boot;preparedUtc=[DateTime]::UtcNow.ToString('O')}; Save-State
            Write-Host '准备已保存。请自行重启，再双击开始验证；不要先启动游戏。'; break
        }
        do {
            $again=$false; $relative="steps/$id/$([DateTime]::UtcNow.ToString('yyyyMMdd-HHmmssfff'))"; $current=Join-Path $Output $relative
            New-Item -ItemType Directory -Force $current | Out-Null
            $record=@{status='running';source=$(if($Coordinator){'coordinator'}else{'user'});startedUtc=[DateTime]::UtcNow.ToString('O');directory=$relative;references=$step.references;answers=@();runs=@();comparisons=@();observationsComplete=$true}
            $state.steps[$id]=$record; Save-State
            if($Coordinator){$record.answers=@($step.questions|ForEach-Object {@{question=$_;answer='协调者无人值守，见证据';source='coordinator';note=$preflight[$id].expected;timestampUtc=[DateTime]::UtcNow.ToString('O')}});Save-State}
            try {
                if ($step.wallpaper -and !$DryRun) {
                    [IO.File]::WriteAllText("$wallPath.new",[VerificationWallpaper]::CaptureJson())
                    Move-Item "$wallPath.new" $wallPath -Force
                }
                if ($step.kind -eq 'lft') {
                    $answer=Ask '有使用.lft的游戏吗？1 有 / 2 没有 / 3 不知道' '2'
                    $record.answers+=@{question='真实LFT语料';answer=$answer;note=(Ask '游戏/文件名与已知字体设置（没有可留空）' '')}
                    $record.status='skipped'; $record.reason='缺少经确认的真实LFT语料；等待协调者按用户提供的字体构建实验。'
                } else {
                    $runs=@($step.runs)
                    if ($step.kind -eq 'reboot') {
                        $record.coldBootConfirmed=(!$DryRun -and $state.reboot.boot -ne $boot)
                        $record.preparedUtc=$state.reboot.preparedUtc; $record.bootUtc=$boot
                        $runs=@(1..3 | ForEach-Object { @{name="startup-$_";engine='Player';game='sample-context';seconds=20;fontCache="$Kit/work/cold-font-cache"} })
                    }
                    foreach ($run in $runs) {
                        $runRecord=@{name=$run.name;engine=$run.engine;path=$run.name;status='running';expected=@('host.json') + $(if($run.engine -eq 'Player' -or $DryRun){@('player-report.json','player.log')}else{@()})}
                        $record.runs+=@($runRecord);Save-State
                        try{
                        $game=if ($run.game) { Join-Path $Kit $run.game } else { Join-Path $Kit "cases/$($run.case)" }
                        $seconds=if ($run.seconds) { [int]$run.seconds } else { 120 }
                        if ($DryRun -and $step.kind -eq 'soak') { $seconds=8 }
                        $args=@{Kit=$Kit;Game=$game;Output="$current/$($run.name)";Engine=$run.engine;Case=$run.case;Seconds=$seconds;DryRun=$DryRun}
                        if($Coordinator){
                            $spec=$preflight[$id];$rule=$spec.runs[$run.name]
                            $args.Unattended=$true
                            if($spec.allRuns.automation){$args.Automation=$spec.allRuns.automation}
                            if($rule.automation){$args.Automation=$rule.automation}
                            if($rule.seconds){$args.Seconds=[int]$rule.seconds}
                            if($rule.hidden){$args.Hidden=$true}
                            if($rule.automated){$args.Automated=$true;$args.Scenario=Join-Path $Kit "scripts/scenarios/$($rule.scenario)"}
                            if($CoordinatorRecordAudio -and $spec.recordAudio -and !$DryRun){$args.RecordAudio=$true}
                            $remaining=[int][math]::Floor($GlobalSeconds-$clock.Elapsed.TotalSeconds-10)
                            if($remaining -lt 5){throw 'Coordinator global deadline before run'}
                            $args.WallTimeoutSeconds=[math]::Min($remaining,$args.Seconds+15)
                        }
                        if ($state.recordAudio -eq '1' -and $id -in 'media','midi-bank') { $args.RecordAudio=$true }
                        if ($run.game -eq 'sample-context') { $args.IntervalMs=50 }
                        if ($run.import) { $args.ImportSave=Resolve-Evidence $run.import $current; if (!(Test-Path $args.ImportSave)) { throw "缺少输入存档：$($run.import)" } }
                        if ($run.inactive) { $args.Inactive=$run.inactive }
                        if ($run.soundFont) { $args.SoundFont=Join-Path $Kit $run.soundFont }
                        if ($run.midiBank) { $args.MidiBank=$run.midiBank }
                        if ($run.fontCache) { $args.FontCache=$run.fontCache }
                        if ($run.scenario) { $args.Scenario=Join-Path $Kit "scripts/scenarios/$($run.scenario)" }
                        if ($run.automated) { $args.Automated=$true }
                        if ($run.ContainsKey('loadSlot')) { $args.LoadSlot=[int]$run.loadSlot }
                        if ($DryRun -and $run.dryScenario) { $args.Scenario=Join-Path $Kit "scripts/scenarios/$($run.dryScenario)" }
                        if ($DryRun -and $run.game -eq 'official-mes-control' -and !$args.Scenario) {
                            $args.Scenario=Join-Path $Kit $(if($run.name.StartsWith('cold-',[StringComparison]::Ordinal)){'scripts/scenarios/official-continue.json'}else{'scripts/scenarios/official-cg.json'})
                        }
                        if ($DryRun -and $run.game -eq 'sample-context' -and !$args.Scenario -and $step.kind -notin 'reboot','soak') { $args.Scenario=Join-Path $Kit 'scripts/scenarios/sample-title.json' }
                        if ($DryRun -and $run.name.StartsWith('warm-', [StringComparison]::Ordinal)) { $args.Scenario=Join-Path $Kit 'scripts/scenarios/transient-direct-warm.json' }
                        if($DryRun -and $Coordinator -and $id -eq 'menu-layout'){$args.Scenario=Join-Path $Kit 'scripts/scenarios/menu-review.json'}
                        if(!$Coordinator){
                            if ($run.instructions) { Write-Host $run.instructions }
                            Write-Host "现在运行：$($run.name)（$($run.engine)）"
                            if (!$DryRun -and !$run.automated) { [void](Read-Host '准备好后按回车；完成真人操作后正常关闭游戏窗口') }
                        }
                        & "$PSScriptRoot/Invoke-VerificationSession.ps1" -Arguments $args
                        if($Coordinator -and !$DryRun -and $preflight[$id].recordAudio){
                            $audioPath="$current/$($run.name)/audio-segments.json"
                            if(!(Test-Path $audioPath)){throw 'Required coordinator audio evidence was not recorded (use -RecordAudio)'}
                            $audio=Get-Content $audioPath -Raw|ConvertFrom-Json
                            if(!$audio.levelMetricsAvailable -or $audio.error -or !$audio.segments.Count){throw 'Coordinator loopback levels unavailable; retain the recording diagnostics'}
                        }
                        $runRecord.status='completed'
                        }catch{$runRecord.status='failed';$runRecord.error=$_.Exception.Message;$record.observationsComplete=$false}
                        finally{Save-State;if($Coordinator){Write-Host "[$id/$($run.name)] $($runRecord.status) $($runRecord.error)"}}
                    }
                    $compareIndex=0
                    $comparisons=@($step.compare)
                    foreach ($compare in $comparisons | Where-Object { $null -ne $_ }) {
                        $compareIndex++; $destination="$current/compare-$compareIndex"
                        $reference=Resolve-Evidence $compare.reference $current; $playerResult=Resolve-Evidence $compare.player $current
                        $comparisonKit=if($compare.game){Join-Path $Kit $compare.game}else{$Kit}
                        $arguments=@('verify-compare',"$reference/saves","$playerResult/saves",'--kit',$comparisonKit,'--output',$destination)
                        if ($compare.ContainsKey('slot')) { $arguments+=@('--slot',$compare.slot.ToString()) }
                        if ($compare.allVariables) { $arguments+='--all-variables' }
                        & "$Kit/bin/LiveMaker.Cli/lmplayer.exe" @arguments > "$current/compare-$compareIndex.log" 2>&1
                        $code=$LASTEXITCODE
                        $record.comparisons+=@{path="compare-$compareIndex/report.json";exitCode=$code;slot=$compare.slot}
                        if ($code -gt 1) { throw '比较器执行失败，请保留日志。' }
                        if (!(Test-Path "$destination/report.json") -or !(Get-Content "$destination/report.json" -Raw | ConvertFrom-Json).Complete) { $record.observationsComplete=$false }
                    }
                    foreach ($question in $step.questions) {
                        if($Coordinator){continue}
                        $answer=Ask "$question 1 一致/正常 / 2 略有差异 / 3 明显不同/失败 / 4 没观察到" '4'
                        while ($answer -notin '1','2','3','4') { $answer=Ask '请输入1、2、3或4' '4' }
                        $record.answers+=@{question=$question;answer=$answer;note=(Ask '备注（可空）' '演练：未进行真人观察');timestampUtc=[DateTime]::UtcNow.ToString('O')}
                    }
                    $record.status=if($record.observationsComplete){'completed'}else{'failed'}
                    if (!$record.observationsComplete) { $record.error='缺少必需观测/存档；请查看比较报告，可重做或跳过本步。' }
                    if ($step.kind -eq 'reboot') { $state.reboot=$null }
                }
            } catch {
                $record.status='failed'; $record.error=$_.Exception.Message; Write-Host "此步骤失败：$($record.error)" -ForegroundColor Yellow
            } finally {
                if (!$DryRun) { Restore-Wallpaper }
                $diagnostics=@($record.error)
                foreach($runResult in $record.runs){
                    $diagnostics+=@($runResult.error)
                    $stderr=Join-Path $current "$($runResult.path)/stderr.log"
                    if(Test-Path $stderr){$diagnostics+=Get-Content $stderr -Raw}
                }
                foreach($comparison in $record.comparisons){$path=Join-Path $current $comparison.path;if(Test-Path $path){$diagnostics+=@((Get-Content $path -Raw|ConvertFrom-Json).Errors)}}
                $text=$diagnostics -join "`n";$record.knownIssues=@()
                if($text.Contains('VM save supplement does not match the native slot')){$record.knownIssues+='mismatched-player-save-supplement'}
                if($id -eq 'menu-layout'){$record.knownIssues+='COMP-MENU-AUTO-01'}
                $record.endedUtc=[DateTime]::UtcNow.ToString('O'); Save-State
            }
            $choice=if($Coordinator){''}else{Ask '回车继续 / R重做本步 / S标为跳过 / Q打包退出' ''}
            if ($choice -eq 'r') { $again=$true }
            elseif ($choice -eq 's') { $record.status='skipped'; $record.reason=Ask '跳过原因' ''; Save-State }
            elseif ($choice -eq 'q') { break }
        } while ($again)
        if ($choice -eq 'q') { break }
    }
    if($DryRun){
        $unexpected=@($state.steps.GetEnumerator()|Where-Object {$_.Value.status -eq 'failed' -and !@($_.Value.knownIssues|Where-Object {$_ -in 'mismatched-player-save-supplement','COMP-MENU-AUTO-01'}).Count})
        if($unexpected.Count){throw ('DryRun unexpected failures: '+(($unexpected|ForEach-Object {$_.Key}) -join ', '))}
    }
} catch {
    Write-Json "$Output/fatal-error.json" @{timestampUtc=[DateTime]::UtcNow.ToString('O');message=$_.Exception.Message;stack=$_.ScriptStackTrace}
    Write-Host '验证中断，已采集的数据和进度将在退出前保存。请把错误文字一起反馈。' -ForegroundColor Yellow
    throw
} finally {
    try {
        if (!$DryRun -and ("VerificationHostProbe" -as [type])) { Restore-Wallpaper }
        if ($script:state) {
            Save-State
            if($Coordinator){
                $entries=@($state.steps.GetEnumerator()|Where-Object {$_.Value.source -eq 'coordinator'}|ForEach-Object {@{id=$_.Key;status=$_.Value.status;error=$_.Value.error;directory=$_.Value.directory;knownIssues=$_.Value.knownIssues}})
                Write-Json "$Output/coordinator-summary.json" @{schema=1;dryRun=[bool]$DryRun;wallMs=$clock.ElapsedMilliseconds;steps=$entries;
                    completedCount=@($entries|Where-Object status -eq completed).Count;failedCount=@($entries|Where-Object status -eq failed).Count;recordAudio=[bool]$CoordinatorRecordAudio}
            }
            Export-Feedback | Out-Null
        }
    }
    finally { if ($kitLock) { $kitLock.Dispose() };if ($lock) { $lock.Dispose() } }
}
