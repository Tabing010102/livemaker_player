# Independent Windows I386 DirectShow probe matrix; never starts an original runtime or loads live.dll.
#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$Output,
    [Parameter(Mandatory)][string]$Media,
    [Parameter(Mandatory)][string]$Ffmpeg,
    [string]$Compiler='C:\Program Files (x86)\Dev-Cpp\MinGW32\bin\gcc.exe',
    [ValidateSet('file','async','rgb24','asf')][string[]]$Modes=@('file','async','rgb24'),
    [switch]$NoIndexOnly
)
$ErrorActionPreference='Stop'
$Output=[IO.Path]::GetFullPath($Output);$Media=[IO.Path]::GetFullPath($Media)
if((Test-Path $Output) -and (Get-ChildItem $Output -Force)){throw 'Fresh DirectShow evidence output required'}
New-Item -ItemType Directory -Force "$Output/media","$Output/logs"|Out-Null
& $Compiler -m32 -std=gnu99 -O2 -Wall -Wextra -Werror -static-libgcc -o "$Output/DShowProbe.exe" "$PSScriptRoot/DShowProbe.c" -lole32 -lshell32
if($LASTEXITCODE){throw 'I386 diagnostic build failed'}
$pe=[IO.File]::ReadAllBytes("$Output/DShowProbe.exe");$header=[BitConverter]::ToInt32($pe,0x3c)
if([BitConverter]::ToUInt16($pe,$header+4) -ne 0x14c){throw 'Expected I386 diagnostic'}
$inputs=[Collections.Generic.List[object]]::new()
foreach($file in 'timecode.wmv','timecode.mpg','timecode.avi','timecode.rgb.avi'){
    Copy-Item "$Media/$file" "$Output/media/$file"
    $inputs.Add(@{id=$file;path="$Output/media/$file";origin='unchanged kit control'})
}
foreach($video in 'wmv1','wmv2'){foreach($audio in $false,$true){foreach($gop in 1,50){foreach($indexed in $true,$false){
    $name="$video-$(if($audio){'wmav2'}else{'silent'})-g$gop-$(if($indexed){'indexed'}else{'nonseekable'}).wmv"
    $path="$Output/media/$name"
    $args=@('-hide_banner','-loglevel','error','-y','-i',"$Media/timecode.rgb.avi",'-map','0:v:0','-t','3','-c:v',$video,'-g',"$gop",'-pix_fmt','yuv420p')
    if($audio){$args+=@('-map','0:a:0','-c:a','wmav2','-ar','48000','-b:a','128k')}else{$args+='-an'}
    $args+=@('-f','asf')
    if($indexed){& $Ffmpeg @args $path;if($LASTEXITCODE){throw "Media generation failed: $name"}}
    else{
        # A pipe sets broadcast/unpatched lengths, but this FFmpeg still appends an index.
        # Use plain ASF, not asf_stream's MMS wrapper; true no-index controls follow below.
        $si=[Diagnostics.ProcessStartInfo]::new($Ffmpeg);$si.UseShellExecute=$false;$si.RedirectStandardOutput=$true;$si.RedirectStandardError=$true
        foreach($arg in $args+@('pipe:1')){$si.ArgumentList.Add($arg)}
        $process=[Diagnostics.Process]::Start($si);$errors=$process.StandardError.ReadToEndAsync();$file=[IO.File]::Create($path)
        try{$process.StandardOutput.BaseStream.CopyTo($file);$process.WaitForExit();if($process.ExitCode){throw $errors.GetAwaiter().GetResult()}}
        finally{$file.Dispose();$process.Dispose()}
    }
    $inputs.Add(@{id=$name;path=$path;video=$video;audio=$audio;gop=$gop;seekableMux=$indexed})
}}}}
foreach($asset in @($inputs.ToArray()|Where-Object {$_.seekableMux})){
    $name=$asset.id.Replace('-indexed.wmv','-noindex.wmv');$path="$Output/media/$name"
    & uv run --no-project python "$PSScriptRoot/asf_index.py" $asset.path $path | Out-Null
    if($LASTEXITCODE){throw "ASF index removal failed: $name"}
    $inputs.Add(@{id=$name;path=$path;video=$asset.video;audio=$asset.audio;gop=$asset.gop;seekableMux=$true;indexRemoved=$true;indexedSource=$asset.path})
}
if($NoIndexOnly){$inputs=[Collections.Generic.List[object]]@($inputs.ToArray()|Where-Object indexRemoved)}
$results=[Collections.Generic.List[object]]::new()
foreach($asset in $inputs){
    $asset.sha256=(Get-FileHash $asset.path).Hash
    foreach($mode in $Modes){
        $log="$Output/logs/$($asset.id).$mode.jsonl"
        $si=[Diagnostics.ProcessStartInfo]::new("$Output/DShowProbe.exe");$si.UseShellExecute=$false;$si.WorkingDirectory=$Output
        foreach($arg in @($asset.path,$log,$mode)){$si.ArgumentList.Add($arg)}
        $watch=[Diagnostics.Stopwatch]::StartNew();$process=[Diagnostics.Process]::Start($si);$timeout=$false
        try{if(!$process.WaitForExit(20000)){$timeout=$true;$process.Kill($true);$process.WaitForExit()};$exit=$process.ExitCode}finally{$process.Dispose()}
        $events=@(if(Test-Path $log){Get-Content $log|ForEach-Object {$_|ConvertFrom-Json -AsHashtable}})
        $final=@($events|Where-Object event -eq result|Select-Object -Last 1)
        $results.Add(@{id=$asset.id;mode=$mode;exitCode=$exit;timeout=$timeout;wallMs=$watch.ElapsedMilliseconds;
            complete=[bool]($final.Count -and $final[0].complete);videoConnections=$(if($final.Count){$final[0].videoConnections}else{0});
            rgb24Bytes=$(if($final.Count){$final[0].rgb24Bytes}else{0});
            filters=@($events|Where-Object event -eq filter);calls=@($events|Where-Object event -eq call);log=$log})
        Write-Host "$($asset.id) $mode exit=$exit timeout=$timeout complete=$($results[-1].complete)"
        @{schema=1;machine='I386';nativeExecuted=$false;inputs=@($inputs.ToArray());runs=@($results.ToArray())}|ConvertTo-Json -Depth 15|Set-Content "$Output/results.json" -Encoding utf8
    }
}
@{sourceSha256=(Get-FileHash "$PSScriptRoot/DShowProbe.c").Hash;exeSha256=(Get-FileHash "$Output/DShowProbe.exe").Hash;
    compiler=(& $Compiler --version|Select-Object -First 1);ffmpeg=(& $Ffmpeg -version|Select-Object -First 1);os=[Environment]::OSVersion.VersionString;bits=32;nativeExecuted=$false}|
    ConvertTo-Json|Set-Content "$Output/build-info.json" -Encoding utf8
if(@($results|Where-Object {$_.exitCode -ne 0 -or $_.timeout -or !$_.complete -or $_.videoConnections -le 0 -or ($_.mode -eq 'rgb24' -and $_.rgb24Bytes -le 0)}).Count){throw 'DirectShow matrix has failures; inspect results.json and per-call logs'}
