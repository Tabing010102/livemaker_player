param(
    [Parameter(Mandatory)] [string] $Ffmpeg,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [string] $TimelineDirectory,
    [string] $ReferenceDirectory
)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$formats = @(
    @{ Name='mpeg1.mpg'; Video='mpeg1video'; Audio='mp2'; Extra=@('-r','25') },
    @{ Name='mpeg2.mpg'; Video='mpeg2video'; Audio='mp2'; Extra=@('-r','25') },
    @{ Name='movie.avi'; Video='mpeg4'; Audio='pcm_s16le'; Extra=@() },
    @{ Name='movie.wmv'; Video='wmv2'; Audio='wmav2'; Extra=@() },
    @{ Name='movie.asf'; Video='wmv2'; Audio='wmav2'; Extra=@() }
)
foreach ($format in $formats) {
    $arguments = @('-hide_banner','-loglevel','error','-y','-f','lavfi','-i','testsrc2=size=160x96:rate=30',
        '-f','lavfi','-i','sine=frequency=660:sample_rate=48000','-t','3','-c:v',$format.Video,'-c:a',$format.Audio)
    $arguments += $format.Extra
    $arguments += (Join-Path $OutputDirectory $format.Name)
    & $Ffmpeg @arguments
    if ($LASTEXITCODE -ne 0) { throw "Generating $($format.Name) failed." }
}
if ($TimelineDirectory) {
    New-Item -ItemType Directory -Force $TimelineDirectory | Out-Null
    # Indexed 72 s AVI, 24 fps with B frames, at most half a second between keys; 44.1 -> 48 kHz PCM.
    & $Ffmpeg -v error -y -f lavfi -i 'testsrc2=size=320x180:rate=24' -f lavfi -i 'sine=frequency=567:sample_rate=44100' -t 72 -c:v mpeg4 -g 12 -bf 2 -q:v 6 -c:a pcm_s16le "$TimelineDirectory/long.avi"
    if ($LASTEXITCODE) { throw 'Generating long.avi failed.' }
    & $Ffmpeg -v error -y -i "$TimelineDirectory/long.avi" -t 1 -map 0:v -c copy "$TimelineDirectory/one.avi"
    if ($LASTEXITCODE) { throw 'Extracting short video failed.' }
    & $Ffmpeg -v error -y -i "$TimelineDirectory/one.avi" -i "$TimelineDirectory/long.avi" -t 5 -map 0:v -map 1:a -c copy "$TimelineDirectory/short-video.avi"
    if ($LASTEXITCODE) { throw 'Generating short-video.avi failed.' }
    & $Ffmpeg -v error -y -f lavfi -i 'testsrc2=size=160x96:rate=25:duration=2' -vf "select='not(between(n,10,24))'" -fps_mode vfr -c:v mpeg4 "$TimelineDirectory/vfr.mkv"
    if ($LASTEXITCODE) { throw 'Generating vfr.mkv failed.' }
}
foreach ($format in @(@{Name='tone.wma';Codec='wmav2'},@{Name='tone.mp3';Codec='libmp3lame'})) {
    & $Ffmpeg -hide_banner -loglevel error -y -f lavfi -i 'sine=frequency=440:sample_rate=48000' -t 3 -c:a $format.Codec (Join-Path $OutputDirectory $format.Name)
    if ($LASTEXITCODE -ne 0) { throw "Generating $($format.Name) failed." }
}
if ($ReferenceDirectory) {
    New-Item -ItemType Directory -Force $ReferenceDirectory | Out-Null
    $probe = Join-Path (Split-Path $Ffmpeg) 'ffprobe.exe'
    foreach ($name in @($formats.Name) + 'tone.wma','tone.mp3') {
        $file = Join-Path $OutputDirectory $name
        $info = & $probe -v error -show_entries 'format=duration:stream=duration' -of json $file | ConvertFrom-Json
        if ($LASTEXITCODE) { throw "Probing $name failed." }
        $seconds = (@($info.format.duration; $info.streams.duration) | Where-Object { $_ -and $_ -ne 'N/A' } | ForEach-Object { [double]$_ } | Measure-Object -Maximum).Maximum
        & $Ffmpeg -v error -y -threads 1 -i $file -map 0:a:0 -vn -af 'pan=stereo|c0=c0|c1=c0,apad' -t $seconds -ar 48000 -ac 2 -f f32le "$ReferenceDirectory/$name.f32"
        if ($LASTEXITCODE) { throw "Decoding reference PCM failed: $name" }
        if ($name -in $formats.Name) {
            & $Ffmpeg -v error -y -threads 1 -i $file -map 0:v:0 -an -fps_mode passthrough -pix_fmt rgba -f rawvideo "$ReferenceDirectory/$name.rgba"
            if ($LASTEXITCODE) { throw "Decoding reference RGBA failed: $name" }
        }
    }
}
