param(
    [Parameter(Mandatory)][string]$Output,
    [Parameter(Mandatory)][string]$Runtime,
    [Parameter(Mandatory)][string]$ModernRuntime,
    [Parameter(Mandatory)][string]$Ffmpeg,
    [string]$FfmpegCacheDirectory,
    [string]$SampleGame=$env:LM_SAMPLE_GAME,
    [string]$OfficialDirectory=$env:LM_OFFICIAL_DIR,
    [string]$PublishDirectory,
    [string]$ExtraSteps,[string]$ScratchDirectory
)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot
$Output=[IO.Path]::GetFullPath($Output)
if((Test-Path $Output) -and (Get-ChildItem $Output -Force)){throw 'Output must be empty.'}
$workspace=$repo
while(!(Test-Path "$workspace/AGENTS.md")){ $workspace=Split-Path $workspace; if(!$workspace){throw 'Workspace root not found.'} }
$scratch=if($ScratchDirectory){[IO.Path]::GetFullPath($ScratchDirectory)}else{"$workspace/tmp/p6-kit6"}
if(![IO.Path]::GetFullPath($scratch).StartsWith([IO.Path]::GetFullPath("$workspace/tmp")+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw "Kit scratch must be under workspace tmp: $scratch"}
New-Item -ItemType Directory -Force $scratch | Out-Null
$media="$scratch/generated-media"
$logger="$scratch/native-log/LiveLog.dll"
& "$PSScriptRoot/native-log/Build-LiveLog.ps1" -Output $logger | Out-Host
& "$PSScriptRoot/Generate-KitMedia.ps1" -Ffmpeg $Ffmpeg -Output $media
& dotnet "$repo/src/LiveMaker.Cli/bin/Debug/net10.0/lmplayer.dll" build-verify-kit $Output --runtime $Runtime --sample-game $SampleGame --official-dir $OfficialDirectory --modern-runtime $ModernRuntime --media-dir $media --native-log $logger
if($LASTEXITCODE -ne 0){throw 'build-verify-kit failed.'}
if(!$PublishDirectory){ $PublishDirectory="$scratch/publish"; & "$repo/build/publish.ps1" -OutputDirectory $PublishDirectory | Out-Host }
New-Item -ItemType Directory -Force "$Output/bin","$Output/scripts/scenarios","$Output/media","$Output/测试文件/中文路径" | Out-Null
foreach($program in 'LiveMaker.Player','LiveMaker.Cli'){ Copy-Item -Recurse "$PublishDirectory/$program" "$Output/bin/$program" }
Copy-Item "$PSScriptRoot/*.ps1","$PSScriptRoot/*.cs","$PSScriptRoot/*.py","$PSScriptRoot/guide-steps.json" "$Output/scripts"
Copy-Item "$PSScriptRoot/editor-component-rows.json" "$Output/scripts"
Copy-Item "$PSScriptRoot/coordinator-plan.json" "$Output/scripts"
Copy-Item "$PSScriptRoot/scenarios/*.json","$repo/build/scenarios/*.json" "$Output/scripts/scenarios"
$launcher=([IO.File]::ReadAllText("$PSScriptRoot/Start-Verification.cmd") -replace "`r?`n","`r`n")
if($launcher.ToCharArray()|Where-Object {[int]$_ -gt 127}){throw 'User launcher must be ASCII'}
foreach($name in '开始验证.cmd','Start-Verification.cmd'){[IO.File]::WriteAllText("$Output/$name",$launcher,[Text.Encoding]::ASCII)}
Copy-Item "$PSScriptRoot/先读我.txt" $Output
Copy-Item "$repo/docs/verification/results-template.json" "$Output/scripts/results-template.json"
if(!$FfmpegCacheDirectory){$FfmpegCacheDirectory="$workspace/tmp/ffmpeg-cache"}
$backend=& "$repo/build/dist/ffmpeg/build-media.ps1" -CacheDirectory $FfmpegCacheDirectory -WorkDirectory "$scratch/ffmpeg-build-$([guid]::NewGuid().ToString('N'))"
Copy-Item "$backend/media/*.dll" "$Output/media"
Copy-Item -Recurse -LiteralPath "$backend/licenses" -Destination $Output
Copy-Item "$media/generator-version.txt" "$Output/generator-version.txt"
Set-Content "$Output/测试文件/中文路径/测试.txt" '中文路径读取测试：仅此测试文本。' -Encoding utf8BOM
& "$PSScriptRoot/Prepare-SampleContext.ps1" -Output "$Output/sample-context" -SampleGame $SampleGame
Copy-Item $logger "$Output/sample-context/native/LiveLog.dll"
& "$Output/bin/LiveMaker.Cli/lmplayer.exe" native-command-map "$Output/sample-context/native/Verify.exe" "$Output/sample-context/native/command-map.json"
if($LASTEXITCODE){throw 'Sample native command map failed.'}
foreach($exe in Get-ChildItem $Output -Filter Verify.exe -Recurse){
    if(!(Test-Path (Join-Path $exe.DirectoryName 'LiveLog.dll'))){throw "Missing native logger beside $($exe.FullName)"}
    if(!(Test-Path (Join-Path $exe.DirectoryName 'command-map.json'))){throw "Missing native command map beside $($exe.FullName)"}
}
& "$PSScriptRoot/Prepare-PlayInputs.ps1" -Kit $Output -Repository $repo
$extra=@(Get-Content "$PSScriptRoot/guide-midi.json" -Raw | ConvertFrom-Json -AsHashtable)
$extra+=@(Get-Content "$Output/play-inputs/guide-play.json" -Raw | ConvertFrom-Json -AsHashtable)
if($ExtraSteps){$extra+=@(Get-Content $ExtraSteps -Raw | ConvertFrom-Json -AsHashtable)}
$extra | ConvertTo-Json -Depth 30 | Set-Content "$Output/guide-extra.json" -Encoding utf8
$sha=(& git -C $repo rev-parse HEAD).Trim()
@{schema=2;commit=$sha;dirty=[bool](& git -C $repo status --porcelain);createdUtc=[DateTime]::UtcNow.ToString('O');
  modernRuntimeSha256=(Get-FileHash $ModernRuntime).Hash;mediaGeneratorSha256=(Get-FileHash $Ffmpeg).Hash;
  ffmpeg=(Import-PowerShellDataFile "$repo/build/dist/ffmpeg/lock.psd1").Version;
  localOnly=$true;note='本机生成，含许可语料副本和LGPL媒体后端；反馈zip不包含这些资源。'} | ConvertTo-Json -Depth 8 | Set-Content "$Output/build-info.json" -Encoding utf8
Write-Output "Prepared user kit: $Output"
