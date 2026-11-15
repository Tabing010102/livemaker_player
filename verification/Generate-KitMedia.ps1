param([Parameter(Mandatory)][string]$Ffmpeg,[Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
New-Item -ItemType Directory -Force $Output | Out-Null
# A readable running timecode and a 100ms flash/beep at each whole second share the same source clock.
$filter="drawbox=x=0:y=0:w=iw:h=ih:color=white:t=fill:enable='lt(mod(t,1),0.1)',drawtext=fontfile='C\:/Windows/Fonts/consola.ttf':text='%{pts\:hms}':fontcolor=black:fontsize=24:box=1:boxcolor=white:x=10:y=60"
foreach($format in @(@{name='timecode.mpg';video='mpeg1video';audio='mp2'},@{name='timecode.avi';video='mpeg4';audio='pcm_s16le'},@{name='timecode.wmv';video='wmv2';audio='wmav2'})) {
    & $Ffmpeg -hide_banner -loglevel error -y -f lavfi -i 'testsrc2=size=320x180:rate=25' -f lavfi -i 'aevalsrc=0.25*sin(2*PI*880*t)*lt(mod(t\,1)\,0.1):s=48000' -vf $filter -t 3 -c:v $format.video -c:a $format.audio (Join-Path $Output $format.name)
    if($LASTEXITCODE -ne 0){throw "生成视频失败：$($format.name)"}
}
# Codec-independent native control: BI_RGB DIB video plus PCM, kept separate from MPEG4 AVI.
& $Ffmpeg -hide_banner -loglevel error -y -f lavfi -i 'testsrc2=size=320x180:rate=25' -f lavfi -i 'sine=frequency=880:sample_rate=44100' -vf $filter -t 3 -c:v rawvideo -pix_fmt bgr24 -c:a pcm_s16le (Join-Path $Output 'timecode.rgb.avi')
if($LASTEXITCODE -ne 0){throw '生成无压缩AVI失败'}
foreach($format in @(@{name='tone.wma';codec='wmav2'},@{name='tone.mp3';codec='libmp3lame'})) {
    & $Ffmpeg -hide_banner -loglevel error -y -f lavfi -i 'sine=frequency=440:sample_rate=48000' -t 3 -c:a $format.codec (Join-Path $Output $format.name)
    if($LASTEXITCODE -ne 0){throw "生成声音失败：$($format.name)"}
}
& $Ffmpeg -version > (Join-Path $Output 'generator-version.txt')
