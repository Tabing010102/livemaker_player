param(
    [string]$Game = $env:LM_SAMPLE_GAME, [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][int]$CutMs, [int]$FollowingFrames = 24, [string]$Seed, [int]$Slot = -1,
    [string]$EnterAtMs, [int]$GlyphFadeMs = 0, [switch]$SampleCinema, [switch]$InProcess
)
$ErrorActionPreference = 'Stop'
$dll = Join-Path $PSScriptRoot 'bin\Release\net10.0\LiveMaker.SnapshotProbe.dll'
$game = (Resolve-Path -LiteralPath $Game).Path
$root = if (Test-Path $game -PathType Container) { $game } else { Split-Path $game }
$out = [IO.Path]::GetFullPath($OutputDirectory)
if ($out -eq $root -or $out.StartsWith($root.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase) -or (Test-Path $out)) { throw 'Choose a new evidence directory outside the game.' }
$old = @{}
foreach ($key in 'LM_DATA_DIR','LM_SNAPSHOT_ENTER','LM_SNAPSHOT_GLYPH_MS','LM_SNAPSHOT_CINEMA') { $old[$key] = [Environment]::GetEnvironmentVariable($key) }
try {
    $env:LM_DATA_DIR = "$out\data"; [void][IO.Directory]::CreateDirectory($env:LM_DATA_DIR)
    $env:LM_SNAPSHOT_ENTER = $EnterAtMs
    $env:LM_SNAPSHOT_GLYPH_MS = if ($GlyphFadeMs) { "$GlyphFadeMs" } else { '' }
    $env:LM_SNAPSHOT_CINEMA = if ($SampleCinema) { '1' } else { '' }
    $modes = @('baseline','record','resume'); if ($InProcess) { $modes += 'in-process' }
    foreach ($mode in $modes) {
        $dir = "$out\$mode"; $save = "$dir\saves"; [void][IO.Directory]::CreateDirectory($save)
        $arguments = @($dll,$mode,$CutMs,$FollowingFrames,$game,'--save-dir',$save,'--log',"$dir\player.log",'--lang','original','--midi-bank','none','--font-cache',"$out\font-cache")
        if ($mode -eq 'resume') {
            Copy-Item "$out\record\normal-at-cut.dat" "$save\save.dat"
            Copy-Item "$out\record\saves\snapshots" "$save\snapshots" -Recurse
            if (Test-Path "$out\record\saves\cache") { Copy-Item "$out\record\saves\cache" "$save\cache" -Recurse }
        } else {
            if ($Seed) { Copy-Item -LiteralPath $Seed -Destination "$save\save.dat" }
            if ($Slot -ge 0) { $arguments += @('--load-slot',$Slot) }
        }
        & dotnet @arguments
        if ($LASTEXITCODE) { throw "$mode failed ($LASTEXITCODE): $dir\player.log" }
    }
    $results = foreach ($mode in $modes | Where-Object { $_ -in 'resume','in-process' }) {
        $result = [ordered]@{Mode=$mode}
        foreach ($name in 'trace','state','rgba') {
            $a = [IO.File]::ReadAllLines("$out\baseline\$name.jsonl"); $b = [IO.File]::ReadAllLines("$out\$mode\$name.jsonl")
            $bad = @(for ($i=0; $i -lt [Math]::Max($a.Length,$b.Length); $i++) { if ($a[$i] -cne $b[$i]) { $i } })
            $result[$name] = @{Expected=$a.Length;Actual=$b.Length;Mismatches=$bad.Count;First=$bad[0]}
        }
        $png = @(Get-ChildItem "$out\baseline\*.png")
        $result['PngEqual'] = @($png | Where-Object { (Get-FileHash $_).Hash -eq (Get-FileHash "$out\$mode\$($_.Name)").Hash }).Count
        $result['Pictures'] = @(Get-Content "$out\baseline\rgba.jsonl" | ConvertFrom-Json | Select-Object -ExpandProperty Sha256 -Unique).Count
        [pscustomobject]$result
    }
    $results | ConvertTo-Json -Depth 5 -AsArray | Set-Content "$out\comparison.json" -Encoding utf8NoBOM
    foreach ($r in $results) { if ($r.trace.Mismatches -or !$r.trace.Expected -or $r.state.Mismatches -or $r.rgba.Mismatches -or $r.rgba.Expected -ne ($FollowingFrames+1) -or $r.PngEqual -ne [Math]::Min(3,$FollowingFrames+1)) { throw "Continuation differs: $out\comparison.json" } }
} finally { foreach ($key in $old.Keys) { [Environment]::SetEnvironmentVariable($key,$old[$key]) } }
