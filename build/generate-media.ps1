param(
    [Parameter(Mandatory)] [string] $Ffmpeg,
    [Parameter(Mandatory)] [string] $OutputDirectory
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
foreach ($format in @(@{Name='tone.wma';Codec='wmav2'},@{Name='tone.mp3';Codec='libmp3lame'})) {
    & $Ffmpeg -hide_banner -loglevel error -y -f lavfi -i 'sine=frequency=440:sample_rate=48000' -t 3 -c:a $format.Codec (Join-Path $OutputDirectory $format.Name)
    if ($LASTEXITCODE -ne 0) { throw "Generating $($format.Name) failed." }
}
