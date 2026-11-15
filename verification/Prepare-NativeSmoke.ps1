#requires -Version 7.0
param(
    [string]$Output,
    [string]$Runtime, [string]$ModernRuntime, [string]$SampleArchive, [string]$NativeDll,
    [string]$OfficialDirectory, [string]$Ffmpeg, [string]$ReferenceKit,
    [switch]$SkipBuild
)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot
$workspace=$repo
while(!(Test-Path "$workspace/AGENTS.md")){$workspace=Split-Path $workspace;if(!$workspace){throw 'Workspace not found'}}
$tmp=[IO.Path]::GetFullPath("$workspace/tmp")
$scratch="$tmp/p6-native"
$sha=(& git -C $repo rev-parse --short HEAD).Trim()
if(!$Output){$Output="$tmp/native-smoke/$sha"}
if(!$Runtime){$Runtime="$tmp/Game_runtime.exe"}
if(!$ModernRuntime){$ModernRuntime="$tmp/p6-media/installer/app/LivePlayer.exe"}
if(!$SampleArchive){$SampleArchive="$tmp/verify-kit/final-bed8622/sample-context/native/Verify.exe"}
if(!$NativeDll){$NativeDll="$tmp/verify-kit/final-bed8622/native/live.dll"}
if(!$OfficialDirectory){$OfficialDirectory="$tmp/official"}
if(!$Ffmpeg){$Ffmpeg="$tmp/p6-media/ffmpeg/ffmpeg-master-latest-win64-lgpl-shared/bin/ffmpeg.exe"}
if(!$ReferenceKit){$ReferenceKit="$tmp/verify-kit/final-bed8622"}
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
if($LASTEXITCODE){throw 'Intermediate native kit build failed'}
& dotnet $cli native-smoke build $stage $Output $Runtime $ModernRuntime $source
if($LASTEXITCODE){throw 'Native smoke build failed'}
# Reuse the frozen PLAY inputs from the previous kit for HUMAN checkpoint observations.
# Their Player-generated provenance is retained; these runs do not claim load/save interoperability.
$manifest=Get-Content "$Output/smoke-manifest.json" -Raw|ConvertFrom-Json -AsHashtable
New-Item -ItemType Directory -Force "$Output/seeds"|Out-Null
foreach($spec in @(
    @{id='sample-save';seed='sample-mid'},@{id='play-normal';seed='sample-normal'},@{id='play-true';seed='sample-true'},
    @{id='play-corrupt';seed='sample-corrupt'},@{id='play-sacrifice';seed='sample-sacrifice'},
    @{id='play-official-10';seed='official-10'},@{id='play-official-20';seed='official-20'},@{id='play-official-23';seed='official-23'})){
    $source="$ReferenceKit/play-inputs/$($spec.seed)/save.dat"
    if(!(Test-Path $source)){throw "Missing frozen PLAY input: $source"}
    $template=if($spec.seed.StartsWith('official-')){'official-save'}else{'sample-start'}
    $r=($manifest.runs|Where-Object id -eq $template)|ConvertTo-Json -Depth 15|ConvertFrom-Json -AsHashtable
    $r.id=$spec.id;$r.seed="seeds/$($spec.seed).dat";$r.seedOrigin=$source;$r.seedSha256=(Get-FileHash $source).Hash
    $r.seedProvenance='Frozen prior-kit Player-generated PLAY checkpoint; observe native first human wait only.'
    Copy-Item $source "$Output/$($r.seed)"
    $manifest.runs+=@($r)
}
$restart=($manifest.runs|Where-Object id -eq 'sample-start')|ConvertTo-Json -Depth 15|ConvertFrom-Json -AsHashtable
$restart.id='sample-restart';$restart.dependency='sample-save';$restart.inputSlots=@('GAMESAVEDATA0');$manifest.runs+=@($restart)
$manifest|ConvertTo-Json -Depth 20|Set-Content "$Output/smoke-manifest.json" -Encoding utf8
foreach($name in 'Run-NativeSmoke.ps1','NativeSmokeHost.cs','NativeCapture.cs','NativeLog.ps1','native.le.config') {Copy-Item "$PSScriptRoot/$name" $Output}
New-Item -ItemType Directory -Force "$Output/tools","$Output/build"|Out-Null
Copy-Item "$repo/src/LiveMaker.Cli/bin/Debug/net10.0/*" "$Output/tools" -Recurse
Copy-Item "$PSScriptRoot/Prepare-NativeSmoke.ps1","$PSScriptRoot/Generate-KitMedia.ps1" "$Output/build"
Copy-Item "$stage/kit-manifest.json" "$Output/build/kit-manifest.json"
Copy-Item "$stage/loose/*.lsc" "$Output/build"
Copy-Item "$repo/src/LiveMaker.Core/Verification/NativeSmokeBuilder.cs" "$Output/build"
$plan=Get-Content "$Output/smoke-manifest.json" -Raw|ConvertFrom-Json
@{schema=1;commit=(& git -C $repo rev-parse HEAD).Trim();dirty=[bool](& git -C $repo status --porcelain);stage=$stage;
    runtime=@{path=$Runtime;sha256=(Get-FileHash $Runtime).Hash};modern=@{path=$ModernRuntime;sha256=(Get-FileHash $ModernRuntime).Hash};
    defaultEstimateSeconds=($plan.runs|Where-Object {!$_.sweep}|Measure-Object estimateSeconds -Sum).Sum;
    sweepEstimateSeconds=($plan.runs|Where-Object sweep|Measure-Object estimateSeconds -Sum).Sum;nativeExecuted=$false}|
    ConvertTo-Json -Depth 8|Set-Content "$Output/build-info.json" -Encoding utf8
@'
P6-NATIVE 原版参考冒烟（本机协调者）

pwsh -NoProfile -File <本目录>\Run-NativeSmoke.ps1
pwsh -NoProfile -File <本目录>\Run-NativeSmoke.ps1 -Sweep
pwsh -NoProfile -File <本目录>\Run-NativeSmoke.ps1 -Only video-mpg,video-avi,video-wmv,video-rgb-avi
pwsh -NoProfile -File <本目录>\Run-NativeSmoke.ps1 -DryRun

需要本机已有 PowerShell 7、.NET 10、Locale Emulator。无需输入或答题；请让测试窗口可见。
默认集预计约3–4分钟，Sweep约3–4分钟；全局上限8分钟。-Only自动补上存档依赖。
complete必须：正确尾命令、exit=0、无意外对话框、所需槽/逻辑截图齐全且有窗口截图。
官方标题还会拦截近乎全白的画面。complete是执行健康检查；完整标题/视频动态仍需审核PNG。
stopped中expectedWait=true表示真人项到首个预期等待点，未宣称完成该交互实验。
默认恢复回调写完观测产物即Terminate，避免重跑automatic后续；依赖输入来自本次原版。
Sweep的PLAY真人项沿用旧套件冻结检查点（manifest注明Player生成来源），只到首个等待点；
这不宣称完成读档/重存/结局互通。interop-load未纳入。
结果：results-时间/summary.json、summary.txt及每项日志/存档/截图。把结果目录路径反馈协调者。
启动时清理本包work目录内旧映像；Job关闭会结束本次程序及子进程；不会关闭其它游戏。
重新构建：在对应分支运行 verification/Prepare-NativeSmoke.ps1；详细输入记录于build-info.json。
'@ | Set-Content "$Output/先读我.txt" -Encoding utf8
Write-Host "Prepared native-only smoke: $Output (intermediate audit input: $stage)"
