#requires -Version 7.0
param(
    [string]$Kit=(Split-Path $PSScriptRoot), [string]$Output,
    [switch]$DryRun, [string]$GamesRoot,
    [string]$LocaleEmulator='C:\Program Files (x86)\Locale.Emulator\LEProc.exe'
)
$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
$Kit=[IO.Path]::GetFullPath($Kit)
if(!$Output){$Output=Join-Path $Kit ('results-'+[DateTime]::Now.ToString('yyyyMMdd-HHmmssfff'))}
$Output=[IO.Path]::GetFullPath($Output)
if((Test-Path $Output) -and (Get-ChildItem $Output -Force)){throw 'Please use a fresh output directory.'}
New-Item -ItemType Directory -Force $Output,"$Kit/work"|Out-Null
if(!$GamesRoot){$GamesRoot=Join-Path $Kit 'cases'}
function Json($Path,$Data){$Data|ConvertTo-Json -Depth 20|Set-Content -LiteralPath $Path -Encoding utf8}
function Ask($Text){
    if($DryRun -or [Console]::IsInputRedirected){Write-Host "$Text [演练/关闭输入：4]";return '4'}
    do{$value=Read-Host $Text}while($value -notmatch '^[1-4]$')
    return $value
}
$cases=@(
    @{id='gal-full-ours-first';title='P-GAL-FULL：自制 GAL → 样例 GAL';question='最后提示：1 BEFORE IMG / 2 AFTER OUR GAL / 3 AFTER SAMPLE GAL / 4 没看清'},
    @{id='gal-full-sample-first';title='P-GAL-FULL：样例 GAL → 自制 GAL';question='最后提示：1 BEFORE IMG / 2 AFTER SAMPLE GAL / 3 AFTER OUR GAL / 4 没看清'},
    @{id='menu-full';title='P-MENU-FULL：请点击左右各一项（约9秒）';question='1 两边可见且点击都有 CLICK 提示 / 2 可见但点击无响应 / 3 一侧或两侧不可见 / 4 没看清'},
    @{id='automatic-full';title='automatic FULL：应出现棋盘格和转场，20秒后自动关闭';question='1 棋盘格/转场正常 / 2 黑屏 / 3 有其它画面或弹窗 / 4 没看清'},
    @{id='main-full';title='主菜单 FULL：观察菜单项目，不用进入实验';question='1 菜单项目可见 / 2 只有顶部标题 / 3 黑屏或弹窗 / 4 没看清'}
)
$ordering = (Test-Path "$Kit/build-info.json") -and (Get-Content "$Kit/build-info.json" -Raw | ConvertFrom-Json).kind -eq 'ordering-probe-v3'
if($ordering){
    $cases=@(
        @{id='z-order-classes';title='Z1：组件类型与名称顺序（5秒，自动截图）';question='自动截图：12格应为绿色在上；文字格可见绿色MMMM';automatic=$true},
        @{id='z-order-names';title='Z2：大小写、符号和日文名称（5秒，自动截图）';question='自动截图：8格应为绿色';automatic=$true},
        @{id='z-order-dynamic';title='Z3：重建、改优先级、父子与Flip（约8秒）';question='自动截图：上排绿绿绿→绿红绿→绿绿绿；下方绿→红';automatic=$true},
        $cases[3],$cases[4]
    )
}
$records=[Collections.Generic.List[object]]::new();$fatal=$null
$clock=[Diagnostics.Stopwatch]::StartNew()
try{
    Json "$Output/session.json" @{schema=1;dryRun=[bool]$DryRun;startedUtc=[DateTime]::UtcNow;os=[Environment]::OSVersion.VersionString;
        powershell=$PSVersionTable.PSVersion.ToString();stdinClosed=[Console]::IsInputRedirected;kit=$Kit;gamesRoot=$GamesRoot;launchMethod='LEProc -run + ja-JP per-app config';localeEmulator=$LocaleEmulator}
    foreach($name in 'build-info.json','payload-delta.json') {if(Test-Path "$Kit/$name"){Copy-Item "$Kit/$name" $Output}}
    Write-Host '五项确认，约一分钟。窗口会自行退出或限时关闭；排序页自动截图，菜单/转场按实际所见回答。' -ForegroundColor Cyan
    foreach($case in $cases){
        Write-Host "`n[$($case.id)] $($case.title)" -ForegroundColor Cyan
        $step=Join-Path $Output $case.id;$game=Join-Path $GamesRoot $case.id
        $record=[ordered]@{id=$case.id;title=$case.title;question=$case.question;status='recorded';answer=$null;error=$null}
        $records.Add($record)
        try{
            & "$PSScriptRoot/Run-Session.ps1" -Kit $Kit -Game $game -Output $step -Engine Native -Case $case.id -Seconds 20 -WallTimeoutSeconds 20 -DryRun:$DryRun -LocaleEmulator $LocaleEmulator
        }catch{
            $hostPath=Join-Path $step 'host.json'
            $hostInfo=if(Test-Path $hostPath){Get-Content $hostPath -Raw|ConvertFrom-Json}else{$null}
            # Timed closure is normal for the two non-terminating menu/automatic controls.
            if($hostInfo.watchdog -and $case.id -in 'automatic-full','main-full'){$record.status='timed-stop'}else{$record.status='error';$record.error=$_.Exception.ToString();Write-Host $_.Exception.Message -ForegroundColor Yellow}
        }
        $record.answer=if($case.automatic){'auto-captured'}else{Ask $case.question}
        Json "$step/answer.json" $record
        Json "$Output/summary.json" @($records.ToArray())
    }
}catch{$fatal=$_.Exception.ToString();Json "$Output/fatal-error.json" @{error=$fatal};Write-Host $fatal -ForegroundColor Red}
finally{
    Json "$Output/summary.json" @($records.ToArray())
    Json "$Output/completion.json" @{elapsedMs=$clock.ElapsedMilliseconds;endedUtc=[DateTime]::UtcNow;fatal=$fatal;dryRun=[bool]$DryRun}
    $files=@(Get-ChildItem $Output -File -Recurse|Where-Object {[IO.Path]::GetRelativePath($Output,$_.FullName).Replace('\','/') -notmatch '(^|/)(cache|bundle|work)/'})
    Json "$Output/artifact-inventory.json" @($files|ForEach-Object {@{path=[IO.Path]::GetRelativePath($Output,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash $_.FullName).Hash}})
    $zip=[IO.Compression.ZipFile]::Open("$Output.zip",[IO.Compression.ZipArchiveMode]::Create)
    try{foreach($file in @($files)+@(Get-Item "$Output/artifact-inventory.json")){
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$file.FullName,[IO.Path]::GetRelativePath($Output,$file.FullName).Replace('\','/'),[IO.Compression.CompressionLevel]::Fastest)|Out-Null
    }}finally{$zip.Dispose()}
    Write-Host "`n请发回：$Output.zip" -ForegroundColor Green
}
if($fatal -or @($records|Where-Object status -eq 'error').Count){exit 1}
