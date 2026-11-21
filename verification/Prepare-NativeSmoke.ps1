#requires -Version 7.0
param(
    [string]$Output,
    [string]$Runtime, [string]$ModernRuntime, [string]$SampleArchive, [string]$NativeDll,
    [string]$OfficialDirectory, [string]$Ffmpeg, [string]$ReferenceKit, [string]$ScratchDirectory, [string]$PortraitReference,
    [switch]$SkipBuild
)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot
$workspace=$repo
while(!(Test-Path "$workspace/AGENTS.md")){$workspace=Split-Path $workspace;if(!$workspace){throw 'Workspace not found'}}
$tmp=[IO.Path]::GetFullPath("$workspace/tmp")
$scratch=if($ScratchDirectory){[IO.Path]::GetFullPath($ScratchDirectory)}else{"$tmp/p6-native"}
if(![IO.Path]::GetFullPath($scratch).StartsWith($tmp+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw "Smoke scratch must be under workspace tmp: $scratch"}
$sha=(& git -C $repo rev-parse --short HEAD).Trim()
if(!$Output){$Output="$tmp/native-smoke/$sha"}
if(!$Runtime){$Runtime="$tmp/Game_runtime.exe"}
if(!$ModernRuntime){$ModernRuntime="$tmp/p6-media/installer/app/LivePlayer.exe"}
if(!$ReferenceKit){$ReferenceKit="$tmp/verify-kit/final-$sha"}
if(!$SampleArchive){$SampleArchive="$ReferenceKit/sample-context/native/Verify.exe"}
if(!$NativeDll){$NativeDll="$ReferenceKit/native/live.dll"}
if(!$OfficialDirectory){$OfficialDirectory="$tmp/official"}
if(!$Ffmpeg){$Ffmpeg="$tmp/p6-media/ffmpeg/ffmpeg-master-latest-win64-lgpl-shared/bin/ffmpeg.exe"}
foreach($path in $Runtime,$ModernRuntime,$SampleArchive,$NativeDll){
    $full=[IO.Path]::GetFullPath($path)
    if(!$full.StartsWith($tmp+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw "Native inputs must be tmp copies: $path"}
    if(!(Test-Path $full -PathType Leaf)){throw "Missing tmp input: $path"}
}
$Output=[IO.Path]::GetFullPath($Output)
if((Test-Path $Output) -and (Get-ChildItem $Output -Force)){throw 'Output must be empty; prior smoke results are preserved.'}
New-Item -ItemType Directory -Force $scratch,$Output|Out-Null
if(!$SkipBuild){
    & dotnet build "$repo/LiveMakerPlayer.slnx" -m:1
    if($LASTEXITCODE){throw 'Build failed'}
}
$cli="$repo/src/LiveMaker.Cli/bin/Debug/net10.0/lmplayer.dll"
$source="$scratch/source"
New-Item -ItemType Directory -Force $source|Out-Null
Copy-Item $SampleArchive "$source/Game.exe" -Force;Copy-Item $NativeDll "$source/live.dll" -Force
$stage=[IO.Path]::GetFullPath($ReferenceKit)
if(!(Test-Path "$stage/play-inputs/inputs.json")){throw "Prepare the same-commit full kit first: $stage"}
if(!$SkipBuild){
    $media="$scratch/media"
    $mediaKey=(Get-FileHash "$PSScriptRoot/Generate-KitMedia.ps1").Hash+(Get-FileHash $Ffmpeg).Hash
    if(!(Test-Path "$media/key.txt") -or (Get-Content "$media/key.txt" -Raw).Trim() -ne $mediaKey){
        & "$PSScriptRoot/Generate-KitMedia.ps1" -Ffmpeg $Ffmpeg -Output $media
        $mediaKey|Set-Content "$media/key.txt" -Encoding ascii
    }
    $logger="$scratch/logger/LiveLog.dll"
    & "$PSScriptRoot/native-log/Build-LiveLog.ps1" -Output $logger|Out-Host
    $stage="$scratch/build-$(Get-Date -Format yyyyMMdd-HHmmssfff)"
    & dotnet $cli build-verify-kit $stage --runtime $Runtime --modern-runtime $ModernRuntime --sample-game $source --official-dir $OfficialDirectory --media-dir $media --native-log $logger
    if($LASTEXITCODE){throw 'Native kit build failed'}
}
if(!(Test-Path "$stage/native/Verify.exe")){throw "Native kit input is missing: $stage"}
& dotnet $cli native-smoke build $stage $Output $Runtime $ModernRuntime $source
if($LASTEXITCODE){throw 'Native smoke build failed'}
# Reuse the frozen PLAY inputs from the matching kit for HUMAN checkpoint observations.
# Their Player-generated provenance is retained; these runs do not claim load/save interoperability.
$manifest=Get-Content "$Output/smoke-manifest.json" -Raw|ConvertFrom-Json -AsHashtable
New-Item -ItemType Directory -Force "$Output/seeds"|Out-Null
foreach($r in $manifest.runs|Where-Object routeSeed){
    $info=Get-Content "$ReferenceKit/build-info.json" -Raw|ConvertFrom-Json
    if($info.commit -ne (& git -C $repo rev-parse HEAD).Trim() -or $info.dirty){throw 'Continuation probes require a clean, same-commit full kit.'}
    $r.seed="seeds/$($r.id).dat";$r.seedOrigin="$ReferenceKit/play-inputs/$($r.routeSeed)/save.dat";$r.seedProvenance="Current full-kit Player checkpoint $($info.commit)"
    if($r.generatedSlot){
        $inputInfo=Get-Content "$ReferenceKit/play-inputs/inputs.json" -Raw|ConvertFrom-Json|Where-Object id -eq $r.routeSeed
        $r.seedOrigin=Join-Path $ReferenceKit $inputInfo.generatedSave
        & dotnet $cli verify-select-slot $r.seedOrigin "$Output/$($r.seed)" --slot $r.generatedSlot |Out-Null
        if($LASTEXITCODE){throw "Cannot select diagnostic slot $($r.generatedSlot)"}
    }else{Copy-Item $r.seedOrigin "$Output/$($r.seed)"}
    $r.seedSha256=(Get-FileHash "$Output/$($r.seed)").Hash
}
# Same archive and inputs: an exact old missing-Idle negative and its single-native-field positive.
if(!$PortraitReference){$PortraitReference="$tmp/verify-kit/final-73566ba/play-inputs/sample-true/save.dat"}
if(Test-Path -LiteralPath $PortraitReference -PathType Leaf){
    if(!('LiveMaker.Core.Verification.NativePortraitEvidence' -as [type])){Add-Type -Path "$repo/src/LiveMaker.Cli/bin/Debug/net10.0/LiveMaker.Core.dll"}
    $r=($manifest.runs|Where-Object id -eq 'resume-true-portrait')|ConvertTo-Json -Depth 20|ConvertFrom-Json -AsHashtable
    $currentSeed=Join-Path $Output $r.seed
    $r.id='resume-true-portrait-feedback';$r.seed="seeds/$($r.id).dat";$r.seedOrigin=$PortraitReference
    $r.nativeSeedSha256=[LiveMaker.Core.Verification.NativePortraitEvidence]::MakePairedSeed($PortraitReference,$currentSeed,"$Output/$($r.game)/Verify.exe","$Output/$($r.seed)")
    $r.seedProvenance='73566ba native slot; copy only the HPMP image Idle string from the new route; omit companions';$r.seedSha256=(Get-FileHash "$Output/$($r.seed)").Hash;$manifest.runs+=@($r)
    $control=$r|ConvertTo-Json -Depth 20|ConvertFrom-Json -AsHashtable;$control.id='resume-portrait-missing-idle';$control.seed="seeds/$($control.id).dat";$control.portraitExpectation='eyes-only'
    $control.requiredLogPoints=@($control.requiredLogPoints|Where-Object id -ne 'portrait-idle');$control.seedProvenance='Unchanged 73566ba feedback negative control';$control.nativeSeedSha256=[LiveMaker.Core.Verification.NativePortraitEvidence]::FeedbackHash
    Copy-Item -LiteralPath $PortraitReference -Destination "$Output/$($control.seed)";$control.seedSha256=(Get-FileHash "$Output/$($control.seed)").Hash;$manifest.runs+=@($control)
}
foreach($spec in @(
    @{id='sample-save';seed='sample-mid'},@{id='play-normal';seed='sample-normal'},@{id='play-true';seed='sample-true'},
    @{id='play-corrupt';seed='sample-corrupt'},@{id='play-sacrifice';seed='sample-sacrifice'},
    @{id='play-official-10';seed='official-10'},@{id='play-official-20';seed='official-20'},@{id='play-official-23';seed='official-23'})){
    $source="$ReferenceKit/play-inputs/$($spec.seed)/save.dat"
    if(!(Test-Path $source)){throw "Missing frozen PLAY input: $source"}
    $template=if($spec.seed.StartsWith('official-')){'official-save'}else{'sample-start'}
    $r=($manifest.runs|Where-Object id -eq $template)|ConvertTo-Json -Depth 15|ConvertFrom-Json -AsHashtable
    $r.id=$spec.id;$r.seed="seeds/$($spec.seed).dat";$r.seedOrigin=$source;$r.seedSha256=(Get-FileHash $source).Hash
    $r.seedProvenance='Frozen full-kit Player-generated PLAY checkpoint; observe native first human wait only.'
    Copy-Item $source "$Output/$($r.seed)"
    $manifest.runs+=@($r)
}
$restart=($manifest.runs|Where-Object id -eq 'sample-start')|ConvertTo-Json -Depth 15|ConvertFrom-Json -AsHashtable
$restart.id='sample-restart';$restart.dependency='sample-save';$restart.inputSlots=@('GAMESAVEDATA0');$manifest.runs+=@($restart)
$manifest|ConvertTo-Json -Depth 20|Set-Content "$Output/smoke-manifest.json" -Encoding utf8
foreach($name in 'Run-NativeSmoke.ps1','Compare-TitleControl.ps1','NativeSmokeHost.cs','NativeCapture.cs','NativeLog.ps1','Read-DialogPixels.ps1','native.le.config') {Copy-Item "$PSScriptRoot/$name" $Output}
New-Item -ItemType Directory -Force "$Output/tools","$Output/build"|Out-Null
Copy-Item "$repo/src/LiveMaker.Cli/bin/Debug/net10.0/*" "$Output/tools" -Recurse
Copy-Item "$PSScriptRoot/Prepare-NativeSmoke.ps1","$PSScriptRoot/Generate-KitMedia.ps1" "$Output/build"
Copy-Item "$stage/kit-manifest.json" "$Output/build/kit-manifest.json"
Copy-Item "$stage/loose/*.lsc" "$Output/build"
Copy-Item "$repo/src/LiveMaker.Core/Verification/NativeSmokeBuilder.cs" "$Output/build"
Copy-Item "$repo/src/LiveMaker.Core/Verification/NativeAssetStorage.cs","$repo/src/LiveMaker.Core/Formats/Lns/LnsCompiler.cs" "$Output/build"
Copy-Item "$PSScriptRoot/check-kit.py","$PSScriptRoot/audit-native-lsb.py","$PSScriptRoot/component-audit.py","$PSScriptRoot/editor-component-rows.json" "$Output/build"
Copy-Item "$PSScriptRoot/NativeSmoke-Probes.txt" "$Output/probe-notes.txt"
Copy-Item "$PSScriptRoot/native-dshow" "$Output/build/native-dshow" -Recurse
$plan=Get-Content "$Output/smoke-manifest.json" -Raw|ConvertFrom-Json
@{schema=1;commit=(& git -C $repo rev-parse HEAD).Trim();dirty=[bool](& git -C $repo status --porcelain);stage=$stage;
    runtime=@{path=$Runtime;sha256=(Get-FileHash $Runtime).Hash};modern=@{path=$ModernRuntime;sha256=(Get-FileHash $ModernRuntime).Hash};
    defaultEstimateSeconds=($plan.runs|Where-Object {!$_.sweep}|Measure-Object estimateSeconds -Sum).Sum;
    sweepEstimateSeconds=($plan.runs|Where-Object {$_.sweep -and !$_.onlyExplicit}|Measure-Object estimateSeconds -Sum).Sum;nativeExecuted=$false}|
    ConvertTo-Json -Depth 8|Set-Content "$Output/build-info.json" -Encoding utf8
@'
P6-NATIVE 原版参考冒烟（本机协调者）

pwsh -NoProfile -File <本目录>\Run-NativeSmoke.ps1
pwsh -NoProfile -File <本目录>\Run-NativeSmoke.ps1 -Sweep
pwsh -NoProfile -File <本目录>\Run-NativeSmoke.ps1 -Only video-mpg,video-avi,video-wmv,video-rgb-avi
pwsh -NoProfile -File <本目录>\Run-NativeSmoke.ps1 -DryRun
pwsh -NoProfile -File <本目录>\Run-NativeSmoke.ps1 -Only resume-official,resume-sample,resume-synthetic
pwsh -NoProfile -File <本目录>\Run-NativeSmoke.ps1 -Only resume-push-player,resume-push-native
pwsh -NoProfile -File <本目录>\Run-NativeSmoke.ps1 -Only resume-official-title,resume-true-portrait,clip-nested,input
pwsh -NoProfile -File <本目录>\Run-NativeSmoke.ps1 -Only resume-title-wait,resume-native-title
pwsh -NoProfile -File <本目录>\Run-NativeSmoke.ps1 -Only resume-true-portrait,resume-true-portrait-feedback,resume-portrait-missing-idle,title-native-write,resume-native-title

需要本机已有 PowerShell 7、.NET 10、Locale Emulator。运行器会置前台、移动光标和发送设备输入；运行期间请勿使用电脑。
默认及Sweep预计用时见build-info.json，实际耗时看summary。全局上限8分钟；-Only自动补上存档依赖。
complete必须：正确尾命令、exit=0、无意外对话框、所需槽/逻辑截图齐全且有窗口截图。
官方标题须先稳定命中菜单检查点1200ms，再保存title-ready.png并采样，避免把白色过渡误判为白屏。
transient选项现在可见；cold点(110,128)，warm点(110,164)，并核对真正的预热分支。详见probe-notes.txt。
默认media-full-directshow和media-full-wmp运行用户套件的完整MEDIA-M2页，分别为MPG/AVI与WMP WMV。
包含normal/overlay、暂停、MediaPlay及MovieStop淡出（Wait=FALSE后显式1300ms等待）。Sweep的media-click-directshow点overlay并要求video-click回调；media-click-wmp记录WMP子窗口点击、完整slot47尾点和无回调的expected-limit（回调出现则complete）；media-wait-*保留Wait=TRUE停滞判别。
旧短视频控制都在Sweep；video-wmv及video-wmv-loose保留精确的DirectShow WMV原版限制。
默认还检查focus、input、host、visual-input的标签和反馈；请目视核对PNG后再交给用户。
仅匹配manifest声明的精确Movie/MovieStop页行类型停滞、无弹框/崩溃/启动错误等完整特征时才记expected-limit；其它异常仍计失败，改善后完成则记complete。
summary首行列出complete、expectedWait、expectedLimit和failures；每项保留observedStatus、尾行、退出码、缺少的产物。
视频自动解码save:smoke-video.gal到logical/；DirectShow合成视频完成时必须有有效帧。WMP/overlay原生GAL未包含视频表面，另记videoFrame并保留窗口截图。
stopped中expectedWait=true表示到达明确的输入检查点；样例/官方轮询需白名单页内持续命中1200ms且至少3次。
恢复回调及短程入口在退出前留出至少1200ms提交时间；依赖输入来自本次原版。
focus两项用运行器的小窗口离焦5秒，再切回点Finish；每项保存actions时序并在finally恢复光标。
Sweep的PLAY真人项只到首个等待点。第一组resume要求读新槽、继续游戏并写出新槽50/24。第二组保留非空PushVar，出现弹窗即失败；native自读输入来自依赖automatic。按项查看dialogs.text/textSource、buttons与截图。
结果：results-时间/summary.json、summary.txt及每项日志/存档/截图。把结果目录路径反馈协调者。
启动时清理本包work目录内旧映像；Job关闭会结束本次程序及子进程；不会关闭其它游戏。
重新构建：在对应分支运行 verification/Prepare-NativeSmoke.ps1；详细输入记录于build-info.json。
'@ | Set-Content "$Output/先读我.txt" -Encoding utf8
Write-Host "Prepared native-only smoke: $Output (intermediate audit input: $stage)"
