param([string] $Source, [string] $Bin, [string] $Destination)
$ErrorActionPreference = 'Stop'
$credits = foreach ($line in [IO.File]::ReadAllLines("$PSScriptRoot/notice-ranges.txt")) {
    if (!$line -or $line.StartsWith('#')) { continue }
    $file, $first, $last, $license = $line -split ' ', 4
    "`n$file ($license)"
    $text = [IO.File]::ReadAllLines("$Source/$file")
    $text[([int]$first - 1)..([int]$last - 1)]
}
$preface = [IO.File]::ReadAllText("$PSScriptRoot/upstream-notices.txt").Replace("`r`n", "`n").TrimEnd()
[IO.File]::WriteAllText("$Destination/embedded-NOTICES.txt", "$preface`n$($credits -join "`n")`n")

$probe = "$Source/library-info.exe"
& gcc "-I$Source/installed/include" "$PSScriptRoot/library-info.c" "-L$Source/installed/lib" -lavformat -lavcodec -lswscale -lswresample -lavutil -o $probe
if ($LASTEXITCODE) { throw 'Could not compile FFmpeg library info probe.' }
$savedPath = $env:PATH
try {
    $env:PATH = "$Bin;$savedPath"
    $evidence = & $probe
    if ($LASTEXITCODE) { throw 'Could not read FFmpeg library info.' }
} finally { $env:PATH = $savedPath }
[IO.File]::WriteAllText("$Destination/build.txt", "$($evidence -join "`n")`n")
