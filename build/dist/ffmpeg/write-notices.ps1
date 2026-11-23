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

$evidence = foreach ($tool in 'ffmpeg','ffprobe') {
    foreach ($option in '-version','-buildconf','-L') {
        $lines = & "$Bin/$tool.exe" -hide_banner $option 2>$null
        if ($LASTEXITCODE -ne 0) { throw "$tool $option failed ($LASTEXITCODE)." }
        "`n$tool $option"
        $lines
    }
}
[IO.File]::WriteAllText("$Destination/build.txt", "$($evidence -join "`n")`n")
